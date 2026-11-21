namespace TestingBot.Models;

public sealed record TestInfo(int Id, string Title, string Description, int QuestionCount, int TimeLimitMinutes);

public sealed record OptionInfo(int Id, string Text, bool IsCorrect);

public sealed record QuestionInfo(int Id, int TestId, string Text, int SortOrder, IReadOnlyList<OptionInfo> Options);

public sealed record HistoryItem(string TestTitle, int CorrectCount, int TotalCount, DateTime FinishedAt, double Percent);

public sealed record RatingItem(string Name, double AveragePercent, int Attempts);

public enum AnswerStatus
{
    Accepted,
    Finished,
    AlreadyAnswered,
    Expired,
    NotFound
}

public sealed record AnswerOutcome(
    AnswerStatus Status,
    bool IsCorrect,
    int CorrectCount,
    int TotalCount,
    string TestTitle,
    QuestionInfo? NextQuestion)
{
    public double Percent => TotalCount == 0 ? 0 : Math.Round(CorrectCount * 100.0 / TotalCount, 1);
}
