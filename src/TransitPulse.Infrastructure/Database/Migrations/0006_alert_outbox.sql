-- Stage 5.4: durable outbound alert intents (outbox) for messenger delivery with retry (ADR-0019 / C4).
-- Plain table (not a hypertable): rows are short-lived operational state, not a time-series archive.

CREATE TABLE public.alert_outbox (
    id              uuid             PRIMARY KEY,
    dedup_key       text             NOT NULL,
    recipient       text             NOT NULL,
    body            text             NOT NULL,
    status          text             NOT NULL
        CHECK (status IN ('pending', 'sending', 'sent', 'failed', 'suppressed')),
    attempt_count   integer          NOT NULL DEFAULT 0,
    next_attempt_at timestamptz      NOT NULL DEFAULT now(),
    lease_until     timestamptz,
    last_error      text,
    created_at      timestamptz      NOT NULL DEFAULT now(),
    sent_at         timestamptz,
    CONSTRAINT alert_outbox_dedup_key_unique UNIQUE (dedup_key)
);

CREATE INDEX alert_outbox_claimable
    ON public.alert_outbox (next_attempt_at)
    WHERE status IN ('pending', 'sending');

CREATE INDEX alert_outbox_sending_lease
    ON public.alert_outbox (lease_until)
    WHERE status = 'sending';
