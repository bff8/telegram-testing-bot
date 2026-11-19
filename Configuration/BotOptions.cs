namespace TestingBot.Configuration;

public sealed class BotOptions
{
    public const string SectionName = "Bot";

    public string Token { get; set; } = string.Empty;

    public int DefaultTimeLimitMinutes { get; set; } = 15;

    public int HistoryLimit { get; set; } = 10;

    public int RatingLimit { get; set; } = 5;
}
