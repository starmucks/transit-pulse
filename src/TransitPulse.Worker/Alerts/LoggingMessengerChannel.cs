using TransitPulse.Domain;

namespace TransitPulse.Worker.Alerts;

/// <summary>
/// Stand-in <see cref="IMessengerChannel"/> until stage 5.5 wires Telegram. Logs the payload so Aspire demos show
/// that the outbox path ran without requiring a BotFather token.
/// </summary>
internal sealed partial class LoggingMessengerChannel(ILogger<LoggingMessengerChannel> logger) : IMessengerChannel
{
    /// <inheritdoc />
    public Task SendAsync(MessengerMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();
        LogSent(message.DedupKey, message.Recipient, message.Body.Length);
        return Task.CompletedTask;
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Alert dispatched (logging channel) dedup={DedupKey} recipient={Recipient} bodyChars={BodyChars}")]
    private partial void LogSent(string dedupKey, string recipient, int bodyChars);
}
