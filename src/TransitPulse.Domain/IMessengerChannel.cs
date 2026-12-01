namespace TransitPulse.Domain;

/// <summary>
/// Outbound messenger transport. Subscription matching and incident rules depend on this port, not on Telegram
/// (or any other vendor) APIs, so a second messenger can plug in without changing alert business logic.
/// </summary>
public interface IMessengerChannel
{
    /// <summary>
    /// Delivers one outbound alert to a recipient. Throw only when the message was <em>not</em> delivered; after a
    /// successful hand-off to the messenger, return normally even if a later ack is uncertain (otherwise the outbox
    /// retry path can send a duplicate).
    /// </summary>
    /// <param name="message">Recipient, body and stable dedup key for the alert.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    Task SendAsync(MessengerMessage message, CancellationToken cancellationToken);
}

/// <summary>One outbound alert payload for <see cref="IMessengerChannel"/>.</summary>
/// <param name="Recipient">Messenger-specific address (Telegram chat id, webhook URL, …).</param>
/// <param name="Body">Plain-text body to deliver.</param>
/// <param name="DedupKey">Stable identity used by Redis SET NX and the outbox unique key (C4).</param>
public sealed record MessengerMessage(string Recipient, string Body, string DedupKey);
