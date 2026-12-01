-- Stage 5.5: Telegram (and future messenger) alert subscriptions + match fields on incidents.

ALTER TABLE public.incidents
    ADD COLUMN IF NOT EXISTS mean_delay_sec double precision NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS route_ids text[] NOT NULL DEFAULT '{}';

ALTER TABLE public.incidents
    ALTER COLUMN mean_delay_sec DROP DEFAULT,
    ALTER COLUMN route_ids DROP DEFAULT;

CREATE TABLE public.alert_subscriptions (
    id                    uuid        PRIMARY KEY,
    chat_id               text        NOT NULL,
    feed_id               text        NOT NULL,
    route_id              text        NOT NULL,
    stop_id               text,
    days_of_week          integer[]   NOT NULL,
    window_start_utc      time        NOT NULL,
    window_end_utc        time        NOT NULL,
    delay_threshold_sec   integer     NOT NULL CHECK (delay_threshold_sec >= 0),
    created_at            timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT alert_subscriptions_days_nonempty CHECK (cardinality(days_of_week) > 0),
    CONSTRAINT alert_subscriptions_days_range CHECK (
        days_of_week <@ ARRAY[1, 2, 3, 4, 5, 6, 7]::integer[])
);

-- NULL stop_id still collides with the same natural key (Postgres 15+ NULLS NOT DISTINCT).
ALTER TABLE public.alert_subscriptions
    ADD CONSTRAINT alert_subscriptions_natural_key UNIQUE NULLS NOT DISTINCT (
        chat_id,
        feed_id,
        route_id,
        stop_id,
        days_of_week,
        window_start_utc,
        window_end_utc,
        delay_threshold_sec);

CREATE INDEX alert_subscriptions_feed
    ON public.alert_subscriptions (feed_id);
