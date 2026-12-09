CREATE INDEX stop_times_by_stop_arrival ON gtfs.stop_times (snapshot_id, stop_id, arrival_sec)
    WHERE arrival_sec IS NOT NULL;
