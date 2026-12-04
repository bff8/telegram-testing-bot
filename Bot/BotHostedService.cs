using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TestingBot.Configuration;
using TestingBot.Models;
using TestingBot.Services;

namespace TestingBot.Bot;

public sealed class BotHostedService : BackgroundService
{
    private readonly ITelegramBotClient _bot;
    private readonly TestService _tests;
    private readonly BotOptions _options;
    private readonly ILogger<BotHostedService> _logger;

    public BotHostedService(
        ITelegramBotClient bot,
        TestService tests,
        IOptions<BotOptions> options,
        ILogger<BotHostedService> logger)
    {
        _bot = bot;
        _tests = tests;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var receiverOptions = new ReceiverOptions
        {
            AllowedUpdates = new[] { UpdateType.Message, UpdateType.CallbackQuery }
        };

        _bot.StartReceiving(HandleUpdateAsync, HandleErrorAsync, receiverOptions, stoppingToken);
        _logger.LogInformation("Бот запущен");
        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task HandleUpdateAsync(ITelegramBotClient bot, Update update, CancellationToken cancellationToken)
    {
        if (update.Message is { Text: { } text, From: { } from } message)
        {
            await HandleMessageAsync(message, text, from, cancellationToken);
            return;
        }

        if (update.CallbackQuery is { Message: { } } callback)
        {
            await HandleCallbackAsync(callback, cancellationToken);
        }
    }

    private Task HandleErrorAsync(ITelegramBotClient bot, Exception exception, CancellationToken cancellationToken)
    {
        _logger.LogError(exception, "Ошибка обработки обновления");
        return Task.CompletedTask;
    }

    private async Task HandleMessageAsync(
        Message message,
        string text,
        User from,
        CancellationToken cancellationToken)
    {
        var chatId = message.Chat.Id;
        var command = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant();

        switch (command)
        {
            case "/start":
                await SendStartAsync(chatId, from.FirstName, cancellationToken);
                break;
            case "/help":
                await SendHelpAsync(chatId, cancellationToken);
                break;
            case "/tests":
                await SendTestsAsync(chatId, cancellationToken);
                break;
            case "/history":
                await SendHistoryAsync(from.Id, chatId, cancellationToken);
                break;
            case "/rating":
                await SendRatingAsync(chatId, cancellationToken);
                break;
            default:
                await _bot.SendMessage(
                    chatId,
                    "Неизвестная команда. Список команд: /help",
                    replyMarkup: Keyboards.MainMenu(),
                    cancellationToken: cancellationToken);
                break;
        }
    }

    private async Task HandleCallbackAsync(CallbackQuery callback, CancellationToken cancellationToken)
    {
        var data = callback.Data ?? string.Empty;
        var chatId = callback.Message!.Chat.Id;
        var userId = callback.From.Id;

        if (data == "menu:tests")
        {
            await _bot.AnswerCallbackQuery(callback.Id, cancellationToken: cancellationToken);
            await SendTestsAsync(chatId, cancellationToken);
            return;
        }

        if (data == "menu:history")
        {
            await _bot.AnswerCallbackQuery(callback.Id, cancellationToken: cancellationToken);
            await SendHistoryAsync(userId, chatId, cancellationToken);
            return;
        }

        if (data == "menu:rating")
        {
            await _bot.AnswerCallbackQuery(callback.Id, cancellationToken: cancellationToken);
            await SendRatingAsync(chatId, cancellationToken);
            return;
        }

        if (data.StartsWith("test:", StringComparison.Ordinal))
        {
            await _bot.AnswerCallbackQuery(callback.Id, cancellationToken: cancellationToken);
            await StartTestAsync(callback, chatId, userId, data, cancellationToken);
            return;
        }

        if (data.StartsWith("ans:", StringComparison.Ordinal))
        {
            await AnswerAsync(callback, chatId, userId, data, cancellationToken);
        }
    }

    private async Task StartTestAsync(
        CallbackQuery callback,
        long chatId,
        long userId,
        string data,
        CancellationToken cancellationToken)
    {
        var testId = int.Parse(data[5..]);
        var test = _tests.GetTests().FirstOrDefault(item => item.Id == testId);

        if (test is null)
        {
            await _bot.SendMessage(chatId, "Тест не найден.", cancellationToken: cancellationToken);
            return;
        }

        var attemptId = _tests.StartAttempt(userId, callback.From.Username, callback.From.FirstName, testId);
        var question = _tests.GetFirstQuestion(testId);

        if (question is null)
        {
            await _bot.SendMessage(chatId, "В тесте нет вопросов.", cancellationToken: cancellationToken);
            return;
        }

        var text = $"Тест «{test.Title}»\nВопрос {question.SortOrder} из {test.QuestionCount}\n\n{question.Text}";
        await _bot.SendMessage(
            chatId,
            text,
            replyMarkup: Keyboards.Question(attemptId, question),
            cancellationToken: cancellationToken);
    }

    private async Task AnswerAsync(
        CallbackQuery callback,
        long chatId,
        long userId,
        string data,
        CancellationToken cancellationToken)
    {
        var parts = data.Split(':');
        if (parts.Length != 4 ||
            !int.TryParse(parts[1], out var attemptId) ||
            !int.TryParse(parts[2], out var questionId) ||
            !int.TryParse(parts[3], out var optionId))
        {
            await _bot.AnswerCallbackQuery(callback.Id, cancellationToken: cancellationToken);
            return;
        }

        var outcome = _tests.SubmitAnswer(userId, attemptId, questionId, optionId);

        switch (outcome.Status)
        {
            case AnswerStatus.AlreadyAnswered:
                await _bot.AnswerCallbackQuery(
                    callback.Id,
                    text: "Вы уже ответили на этот вопрос.",
                    showAlert: true,
                    cancellationToken: cancellationToken);
                return;
            case AnswerStatus.NotFound:
                await _bot.AnswerCallbackQuery(
                    callback.Id,
                    text: "Попытка не найдена.",
                    showAlert: true,
                    cancellationToken: cancellationToken);
                return;
            case AnswerStatus.Expired:
                await _bot.AnswerCallbackQuery(
                    callback.Id,
                    text: "Время вышло.",
                    showAlert: true,
                    cancellationToken: cancellationToken);
                await _bot.EditMessageText(
                    chatId,
                    callback.Message!.Id,
                    $"Время на тест «{outcome.TestTitle}» истекло.\n" +
                    $"Правильных ответов: {outcome.CorrectCount} из {outcome.TotalCount} ({outcome.Percent}%).",
                    replyMarkup: Keyboards.AfterResult(),
                    cancellationToken: cancellationToken);
                return;
            case AnswerStatus.Finished:
                await _bot.AnswerCallbackQuery(callback.Id, cancellationToken: cancellationToken);
                await _bot.EditMessageText(
                    chatId,
                    callback.Message!.Id,
                    $"Тест «{outcome.TestTitle}» завершён.\n" +
                    $"Правильных ответов: {outcome.CorrectCount} из {outcome.TotalCount} ({outcome.Percent}%).",
                    replyMarkup: Keyboards.AfterResult(),
                    cancellationToken: cancellationToken);
                return;
            default:
                await _bot.AnswerCallbackQuery(callback.Id, cancellationToken: cancellationToken);
                var next = outcome.NextQuestion!;
                await _bot.EditMessageText(
                    chatId,
                    callback.Message!.Id,
                    $"Тест «{outcome.TestTitle}»\nВопрос {next.SortOrder} из {outcome.TotalCount}\n\n{next.Text}",
                    replyMarkup: Keyboards.Question(attemptId, next),
                    cancellationToken: cancellationToken);
                return;
        }
    }

    private async Task SendStartAsync(long chatId, string firstName, CancellationToken cancellationToken)
    {
        var greeting = string.IsNullOrWhiteSpace(firstName)
            ? "Здравствуйте!"
            : $"Здравствуйте, {firstName}!";

        var text =
            $"{greeting}\n\n" +
            "Этот бот предназначен для прохождения учебных тестов.\n" +
            "Ответы принимаются кнопками, на каждый тест отводится ограниченное время.\n\n" +
            "Команды:\n" +
            "/tests — список тестов\n" +
            "/history — история попыток\n" +
            "/rating — рейтинг участников\n" +
            "/help — помощь\n\n" +
            "Выберите действие на клавиатуре ниже.";

        await _bot.SendMessage(
            chatId,
            text,
            replyMarkup: Keyboards.MainMenu(),
            cancellationToken: cancellationToken);
    }

    private async Task SendHelpAsync(long chatId, CancellationToken cancellationToken)
    {
        var text =
            "Доступные команды:\n\n" +
            "/start — приветствие и главное меню\n" +
            "/tests — выбрать тест и начать прохождение\n" +
            "/history — последние попытки\n" +
            "/rating — рейтинг по среднему результату\n" +
            "/help — эта справка\n\n" +
            "Во время теста отвечайте кнопками. Повторно ответить на вопрос нельзя.";

        await _bot.SendMessage(chatId, text, cancellationToken: cancellationToken);
    }

    private async Task SendTestsAsync(long chatId, CancellationToken cancellationToken)
    {
        var tests = _tests.GetTests();
        if (tests.Count == 0)
        {
            await _bot.SendMessage(chatId, "Тесты пока не добавлены.", cancellationToken: cancellationToken);
            return;
        }

        await _bot.SendMessage(
            chatId,
            "Выберите тест:",
            replyMarkup: Keyboards.Tests(tests),
            cancellationToken: cancellationToken);
    }

    private async Task SendHistoryAsync(long telegramId, long chatId, CancellationToken cancellationToken)
    {
        var history = _tests.GetHistory(telegramId);
        if (history.Count == 0)
        {
            await _bot.SendMessage(
                chatId,
                "История попыток пуста. Начните с команды /tests.",
                cancellationToken: cancellationToken);
            return;
        }

        var lines = new List<string> { "Последние попытки:", string.Empty };
        for (var index = 0; index < history.Count; index++)
        {
            var item = history[index];
            lines.Add(
                $"{index + 1}. {item.TestTitle} — {item.CorrectCount}/{item.TotalCount} " +
                $"({item.Percent}%) — {item.FinishedAt:dd.MM.yyyy HH:mm}");
        }

        await _bot.SendMessage(chatId, string.Join('\n', lines), cancellationToken: cancellationToken);
    }

    private async Task SendRatingAsync(long chatId, CancellationToken cancellationToken)
    {
        var rating = _tests.GetRating();
        if (rating.Count == 0)
        {
            await _bot.SendMessage(
                chatId,
                "Рейтинг пока пуст. Пройдите хотя бы один тест.",
                cancellationToken: cancellationToken);
            return;
        }

        var lines = new List<string> { $"Рейтинг участников (топ-{_options.RatingLimit}):", string.Empty };
        for (var index = 0; index < rating.Count; index++)
        {
            var item = rating[index];
            lines.Add($"{index + 1}. {item.Name} — {item.AveragePercent}% (попыток: {item.Attempts})");
        }

        await _bot.SendMessage(chatId, string.Join('\n', lines), cancellationToken: cancellationToken);
    }
}
