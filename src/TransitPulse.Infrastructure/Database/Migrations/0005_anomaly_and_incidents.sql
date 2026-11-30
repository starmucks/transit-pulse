-- Stage 5.1: persist events.anomaly (bunching) and a draft incidents table for the detector.
-- Timescale unique keys must include the partition time column (same pattern as stop_events).

CREATE TABLE public.anomaly_events (
    id                      text             NOT NULL,
    kind                    text             NOT NULL CHECK (kind IN ('bunching')),
    feed_id                 text             NOT NULL,
    route_id                text             NOT NULL,
    direction_id            smallint         NOT NULL CHECK (direction_id IN (0, 1)),
    follower_vehicle_id     text             NOT NULL,
    leader_vehicle_id       text             NOT NULL,
    follower_trip_id        text             NOT NULL,
    leader_trip_id          text             NOT NULL,
    follower_service_date   date             NOT NULL,
    leader_service_date     date             NOT NULL,
    started_at              timestamptz      NOT NULL,
    confirmed_at            timestamptz      NOT NULL,
    actual_headway_sec      double precision NOT NULL,
    scheduled_headway_sec   double precision NOT NULL,
    written_at              timestamptz      NOT NULL DEFAULT now(),
    PRIMARY KEY (id, confirmed_at)
);

SELECT create_hypertable(
    'public.anomaly_events',
    'confirmed_at',
    chunk_time_interval => INTERVAL '7 days',
    create_default_indexes => false);

CREATE INDEX anomaly_events_feed_route_confirmed
    ON public.anomaly_events (feed_id, route_id, confirmed_at DESC);

ALTER TABLE public.anomaly_events SET (
    timescaledb.compress,
    timescaledb.compress_segmentby = 'feed_id, route_id',
    timescaledb.compress_orderby = 'confirmed_at DESC');

SELECT add_compression_policy('public.anomaly_events', INTERVAL '7 days');
SELECT add_retention_policy('public.anomaly_events', INTERVAL '90 days');

-- Draft for the stage 5.3 detector; columns may grow, but the PK shape stays.
CREATE TABLE public.incidents (
    id                       text             NOT NULL,
    feed_id                  text             NOT NULL,
    status                   text             NOT NULL
        CHECK (status IN ('candidate', 'confirmed', 'unconfirmed', 'resolved')),
    lon                      double precision,
    lat                      double precision,
    started_at               timestamptz      NOT NULL,
    updated_at               timestamptz      NOT NULL,
    title                    text,
    summary                  text,
    digitraffic_message_id   text,
    written_at               timestamptz      NOT NULL DEFAULT now(),
    PRIMARY KEY (id, started_at)
);

SELECT create_hypertable(
    'public.incidents',
    'started_at',
    chunk_time_interval => INTERVAL '7 days',
    create_default_indexes => false);

CREATE INDEX incidents_feed_started
    ON public.incidents (feed_id, started_at DESC);

ALTER TABLE public.incidents SET (
    timescaledb.compress,
    timescaledb.compress_segmentby = 'feed_id',
    timescaledb.compress_orderby = 'started_at DESC');

SELECT add_compression_policy('public.incidents', INTERVAL '7 days');
SELECT add_retention_policy('public.incidents', INTERVAL '90 days');
