using Telegram.Bot.Types.ReplyMarkups;
using TestingBot.Models;

namespace TestingBot.Bot;

public static class Keyboards
{
    public static InlineKeyboardMarkup MainMenu()
    {
        return new InlineKeyboardMarkup(new[]
        {
            new[] { InlineKeyboardButton.WithCallbackData("Тесты", "menu:tests") },
            new[]
            {
                InlineKeyboardButton.WithCallbackData("История", "menu:history"),
                InlineKeyboardButton.WithCallbackData("Рейтинг", "menu:rating")
            }
        });
    }

    public static InlineKeyboardMarkup Tests(IEnumerable<TestInfo> tests)
    {
        var rows = new List<InlineKeyboardButton[]>();
        foreach (var test in tests)
        {
            rows.Add(new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{test.Title} ({test.QuestionCount} вопр., {test.TimeLimitMinutes} мин)",
                    $"test:{test.Id}")
            });
        }

        return new InlineKeyboardMarkup(rows);
    }

    public static InlineKeyboardMarkup Question(int attemptId, QuestionInfo question)
    {
        var rows = new List<InlineKeyboardButton[]>();
        for (var index = 0; index < question.Options.Count; index++)
        {
            var option = question.Options[index];
            rows.Add(new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{index + 1}. {option.Text}",
                    $"ans:{attemptId}:{question.Id}:{option.Id}")
            });
        }

        return new InlineKeyboardMarkup(rows);
    }

    public static InlineKeyboardMarkup AfterResult()
    {
        return new InlineKeyboardMarkup(new[]
        {
            new[] { InlineKeyboardButton.WithCallbackData("Пройти ещё тест", "menu:tests") },
            new[] { InlineKeyboardButton.WithCallbackData("История попыток", "menu:history") }
        });
    }
}
