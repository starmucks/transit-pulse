namespace TransitPulse.Worker.Alerts;

/// <summary>Telegram Bot API settings (stage 5.5). Empty token keeps the logging channel and skips the bot host.</summary>
public sealed class TelegramOptions
{
    /// <summary>Configuration section name.</summary>
    public const string SectionName = "Telegram";

    /// <summary>BotFather token; when blank, <see cref="LoggingMessengerChannel"/> is used and long polling is off.</summary>
    public string BotToken { get; set; } = "";
}
