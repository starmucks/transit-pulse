CREATE TABLE public.eta_predictions (
    decision_at          timestamptz NOT NULL,
    arrival_id           text        NOT NULL,
    stop_id              text        NOT NULL,
    feed_id              text        NOT NULL,
    model_version        text        NOT NULL,
    model_eta_s          float8      NOT NULL,
    schedule_eta_s       float8,
    official_eta_s       float8,
    official_received_at timestamptz,
    PRIMARY KEY (decision_at, arrival_id, stop_id, model_version),
    CHECK ((official_eta_s IS NULL) = (official_received_at IS NULL)),
    CHECK (official_received_at IS NULL OR official_received_at <= decision_at)
);

SELECT create_hypertable('public.eta_predictions', 'decision_at', chunk_time_interval => INTERVAL '1 day');
SELECT add_retention_policy('public.eta_predictions', INTERVAL '14 days');
