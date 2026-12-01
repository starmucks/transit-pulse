namespace TransitPulse.Infrastructure.Alerts;

/// <summary>One row from <c>public.alert_outbox</c>.</summary>
/// <param name="Id">Outbox row id.</param>
/// <param name="DedupKey">Stable alert identity shared with Redis SET NX.</param>
/// <param name="Recipient">Messenger recipient (chat id or future webhook URL).</param>
/// <param name="Body">Plain-text payload.</param>
/// <param name="AttemptCount">How many send attempts have already failed.</param>
public sealed record AlertOutboxRecord(
    Guid Id,
    string DedupKey,
    string Recipient,
    string Body,
    int AttemptCount);
