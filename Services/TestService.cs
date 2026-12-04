using System.Globalization;
using Npgsql;
using Microsoft.Extensions.Options;
using TestingBot.Configuration;
using TestingBot.Data;
using TestingBot.Models;

namespace TestingBot.Services;

public sealed class TestService
{
    private readonly Database _database;
    private readonly BotOptions _options;

    public TestService(Database database, IOptions<BotOptions> options)
    {
        _database = database;
        _options = options.Value;
    }

    public IReadOnlyList<TestInfo> GetTests()
    {
        using var connection = _database.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT t.Id, t.Title, t.Description, t.TimeLimitMinutes, COUNT(q.Id) " +
            "FROM Tests t LEFT JOIN Questions q ON q.TestId = t.Id " +
            "GROUP BY t.Id, t.Title, t.Description, t.TimeLimitMinutes " +
            "ORDER BY t.Id";

        var tests = new List<TestInfo>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            tests.Add(new TestInfo(
                reader.GetInt32(0),
                reader.GetString(1),
                reader.GetString(2),
                Convert.ToInt32(reader.GetInt64(4)),
                reader.GetInt32(3)));
        }

        return tests;
    }

    public int StartAttempt(long telegramId, string? username, string? firstName, int testId)
    {
        using var connection = _database.CreateConnection();
        using var transaction = connection.BeginTransaction();
        var userId = EnsureUser(connection, transaction, telegramId, username, firstName);
        var total = GetQuestionCount(connection, transaction, testId);

        if (total == 0)
        {
            throw new InvalidOperationException("Test has no questions.");
        }

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "INSERT INTO Attempts (UserId, TestId, StartedAt, TotalCount) " +
            "VALUES (@userId, @testId, @startedAt, @total) RETURNING Id;";
        command.Parameters.AddWithValue("@userId", userId);
        command.Parameters.AddWithValue("@testId", testId);
        command.Parameters.AddWithValue("@startedAt", DateTime.UtcNow);
        command.Parameters.AddWithValue("@total", total);
        var attemptId = Convert.ToInt32(command.ExecuteScalar());
        transaction.Commit();
        return attemptId;
    }

    public QuestionInfo? GetFirstQuestion(int testId)
    {
        using var connection = _database.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT Id FROM Questions WHERE TestId = @testId ORDER BY SortOrder LIMIT 1";
        command.Parameters.AddWithValue("@testId", testId);
        var id = command.ExecuteScalar();
        return id is null ? null : LoadQuestion(connection, Convert.ToInt32(id));
    }

    public AnswerOutcome SubmitAnswer(long telegramId, int attemptId, int questionId, int optionId)
    {
        using var connection = _database.CreateConnection();
        using var transaction = connection.BeginTransaction();

        var attempt = LoadAttempt(connection, transaction, attemptId, telegramId);
        if (attempt is null)
        {
            return NotFound();
        }

        if (attempt.FinishedAt is not null)
        {
            return NotFound();
        }

        var question = LoadQuestion(connection, questionId);
        if (question is null || question.TestId != attempt.TestId)
        {
            return NotFound();
        }

        using (var check = connection.CreateCommand())
        {
            check.Transaction = transaction;
            check.CommandText =
                "SELECT COUNT(*) FROM AttemptAnswers WHERE AttemptId = @attemptId AND QuestionId = @questionId";
            check.Parameters.AddWithValue("@attemptId", attemptId);
            check.Parameters.AddWithValue("@questionId", questionId);
            if (Convert.ToInt32(check.ExecuteScalar()) > 0)
            {
                transaction.Rollback();
                return new AnswerOutcome(AnswerStatus.AlreadyAnswered, false, 0, attempt.TotalCount, attempt.Title, null);
            }
        }

        if (DateTime.UtcNow > attempt.StartedAt.AddMinutes(attempt.TimeLimitMinutes))
        {
            var expiredCorrect = CountCorrect(connection, transaction, attemptId);
            Finish(connection, transaction, attemptId, expiredCorrect);
            transaction.Commit();
            return new AnswerOutcome(AnswerStatus.Expired, false, expiredCorrect, attempt.TotalCount, attempt.Title, null);
        }

        bool isCorrect;
        using (var option = connection.CreateCommand())
        {
            option.Transaction = transaction;
            option.CommandText = "SELECT IsCorrect FROM Options WHERE Id = @optionId AND QuestionId = @questionId";
            option.Parameters.AddWithValue("@optionId", optionId);
            option.Parameters.AddWithValue("@questionId", questionId);
            var value = option.ExecuteScalar();
            if (value is null)
            {
                transaction.Rollback();
                return NotFound();
            }

            isCorrect = Convert.ToBoolean(value);
        }

        try
        {
            using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText =
                "INSERT INTO AttemptAnswers (AttemptId, QuestionId, OptionId, IsCorrect, AnsweredAt) " +
                "VALUES (@attemptId, @questionId, @optionId, @isCorrect, @answeredAt)";
            insert.Parameters.AddWithValue("@attemptId", attemptId);
            insert.Parameters.AddWithValue("@questionId", questionId);
            insert.Parameters.AddWithValue("@optionId", optionId);
            insert.Parameters.AddWithValue("@isCorrect", isCorrect);
            insert.Parameters.AddWithValue("@answeredAt", DateTime.UtcNow);
            insert.ExecuteNonQuery();
        }
        catch (PostgresException ex) when (ex.SqlState == "23505")
        {
            transaction.Rollback();
            return new AnswerOutcome(AnswerStatus.AlreadyAnswered, false, 0, attempt.TotalCount, attempt.Title, null);
        }

        var correctCount = CountCorrect(connection, transaction, attemptId);
        var next = GetNextQuestion(connection, transaction, attempt.TestId, question.SortOrder);

        if (next is null)
        {
            Finish(connection, transaction, attemptId, correctCount);
            transaction.Commit();
            return new AnswerOutcome(AnswerStatus.Finished, isCorrect, correctCount, attempt.TotalCount, attempt.Title, null);
        }

        transaction.Commit();
        return new AnswerOutcome(AnswerStatus.Accepted, isCorrect, correctCount, attempt.TotalCount, attempt.Title, next);
    }

    public IReadOnlyList<HistoryItem> GetHistory(long telegramId)
    {
        using var connection = _database.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT t.Title, a.CorrectCount, a.TotalCount, a.FinishedAt " +
            "FROM Attempts a " +
            "JOIN Tests t ON t.Id = a.TestId " +
            "JOIN Users u ON u.Id = a.UserId " +
            "WHERE u.TelegramId = @telegramId AND a.FinishedAt IS NOT NULL " +
            "ORDER BY a.FinishedAt DESC LIMIT @limit";
        command.Parameters.AddWithValue("@telegramId", telegramId);
        command.Parameters.AddWithValue("@limit", _options.HistoryLimit);

        var items = new List<HistoryItem>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var correct = reader.GetInt32(1);
            var total = reader.GetInt32(2);
            var finishedAt = reader.GetDateTime(3).ToLocalTime();
            var percent = total == 0 ? 0 : Math.Round(correct * 100.0 / total, 1);
            items.Add(new HistoryItem(reader.GetString(0), correct, total, finishedAt, percent));
        }

        return items;
    }

    public IReadOnlyList<RatingItem> GetRating()
    {
        using var connection = _database.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT COALESCE(NULLIF(u.FirstName, ''), u.Username, 'Пользователь'), " +
            "AVG(a.CorrectCount * 100.0 / a.TotalCount)::float8, COUNT(*) " +
            "FROM Attempts a JOIN Users u ON u.Id = a.UserId " +
            "WHERE a.FinishedAt IS NOT NULL " +
            "GROUP BY u.Id " +
            "ORDER BY AVG(a.CorrectCount * 100.0 / a.TotalCount)::float8 DESC " +
            "LIMIT @limit";
        command.Parameters.AddWithValue("@limit", _options.RatingLimit);

        var items = new List<RatingItem>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            items.Add(new RatingItem(
                reader.GetString(0),
                Math.Round(reader.GetDouble(1), 1),
                Convert.ToInt32(reader.GetInt64(2))));
        }

        return items;
    }

    private static AnswerOutcome NotFound()
    {
        return new AnswerOutcome(AnswerStatus.NotFound, false, 0, 0, string.Empty, null);
    }

    private static int EnsureUser(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        long telegramId,
        string? username,
        string? firstName)
    {
        using (var upsert = connection.CreateCommand())
        {
            upsert.Transaction = transaction;
            upsert.CommandText =
                "INSERT INTO Users (TelegramId, Username, FirstName, CreatedAt) " +
                "VALUES (@telegramId, @username, @firstName, @createdAt) " +
                "ON CONFLICT(TelegramId) DO UPDATE SET Username = excluded.Username, FirstName = excluded.FirstName";
            upsert.Parameters.AddWithValue("@telegramId", telegramId);
            upsert.Parameters.AddWithValue("@username", (object?)username ?? DBNull.Value);
            upsert.Parameters.AddWithValue("@firstName", (object?)firstName ?? DBNull.Value);
            upsert.Parameters.AddWithValue("@createdAt", DateTime.UtcNow);
            upsert.ExecuteNonQuery();
        }

        using var select = connection.CreateCommand();
        select.Transaction = transaction;
        select.CommandText = "SELECT Id FROM Users WHERE TelegramId = @telegramId";
        select.Parameters.AddWithValue("@telegramId", telegramId);
        return Convert.ToInt32(select.ExecuteScalar());
    }

    private static int GetQuestionCount(NpgsqlConnection connection, NpgsqlTransaction transaction, int testId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM Questions WHERE TestId = @testId";
        command.Parameters.AddWithValue("@testId", testId);
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static QuestionInfo? GetNextQuestion(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int testId,
        int currentSortOrder)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "SELECT Id FROM Questions WHERE TestId = @testId AND SortOrder > @sortOrder ORDER BY SortOrder LIMIT 1";
        command.Parameters.AddWithValue("@testId", testId);
        command.Parameters.AddWithValue("@sortOrder", currentSortOrder);
        var id = command.ExecuteScalar();
        return id is null ? null : LoadQuestion(connection, Convert.ToInt32(id));
    }

    private static QuestionInfo? LoadQuestion(NpgsqlConnection connection, int questionId)
    {
        int testId;
        string text;
        int sortOrder;

        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT TestId, Text, SortOrder FROM Questions WHERE Id = @id";
            command.Parameters.AddWithValue("@id", questionId);
            using var reader = command.ExecuteReader();
            if (!reader.Read())
            {
                return null;
            }

            testId = reader.GetInt32(0);
            text = reader.GetString(1);
            sortOrder = reader.GetInt32(2);
        }

        var options = new List<OptionInfo>();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT Id, Text, IsCorrect FROM Options WHERE QuestionId = @id ORDER BY Id";
            command.Parameters.AddWithValue("@id", questionId);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                options.Add(new OptionInfo(reader.GetInt32(0), reader.GetString(1), reader.GetBoolean(2)));
            }
        }

        return new QuestionInfo(questionId, testId, text, sortOrder, options);
    }

    private static AttemptRow? LoadAttempt(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int attemptId,
        long telegramId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "SELECT a.UserId, a.TestId, a.StartedAt, a.FinishedAt, a.TotalCount, t.TimeLimitMinutes, t.Title " +
            "FROM Attempts a " +
            "JOIN Users u ON u.Id = a.UserId " +
            "JOIN Tests t ON t.Id = a.TestId " +
            "WHERE a.Id = @attemptId AND u.TelegramId = @telegramId";
        command.Parameters.AddWithValue("@attemptId", attemptId);
        command.Parameters.AddWithValue("@telegramId", telegramId);

        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        var startedAt = reader.GetDateTime(2);

        DateTime? finishedAt = reader.IsDBNull(3) ? null : reader.GetDateTime(3);

        return new AttemptRow(
            reader.GetInt32(0),
            reader.GetInt32(1),
            startedAt,
            finishedAt,
            Convert.ToInt32(reader.GetInt64(4)),
            reader.GetInt32(5),
            reader.GetString(6));
    }

    private static int CountCorrect(NpgsqlConnection connection, NpgsqlTransaction transaction, int attemptId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "SELECT COUNT(*) FROM AttemptAnswers WHERE AttemptId = @attemptId AND IsCorrect = true";
        command.Parameters.AddWithValue("@attemptId", attemptId);
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static void Finish(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int attemptId,
        int correctCount)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            "UPDATE Attempts SET FinishedAt = @finishedAt, CorrectCount = @correct WHERE Id = @attemptId";
        command.Parameters.AddWithValue("@finishedAt", DateTime.UtcNow);
        command.Parameters.AddWithValue("@correct", correctCount);
        command.Parameters.AddWithValue("@attemptId", attemptId);
        command.ExecuteNonQuery();
    }

    private sealed record AttemptRow(
        int UserId,
        int TestId,
        DateTime StartedAt,
        DateTime? FinishedAt,
        int TotalCount,
        int TimeLimitMinutes,
        string Title);
}
