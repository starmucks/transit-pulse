"""Causal official ETA lookups for the MBTA and Entur archives."""

import bisect
import xml.etree.ElementTree as ET
from collections import defaultdict
from datetime import date, datetime, timedelta, timezone

from eta_context import timestamp


UTC = timezone.utc
ENTUR_MAX_AGE = timedelta(minutes=3)


def archive_records(root, parts, first, last):
    import pyarrow.parquet as pq

    records = []
    for part in parts:
        path = root / part["path"]
        for row in pq.read_table(path, columns=["received_at_unix_ms", "payload"]).to_pylist():
            received = datetime.fromtimestamp(row["received_at_unix_ms"] / 1000, UTC)
            if first <= received < last:
                records.append((received, row["payload"]))
    return sorted(records, key=lambda row: row[0])


def unique_call(calls, stop, sequence):
    matches = [
        (stop_id, order) for stop_id, order in calls
        if (not stop or stop_id == stop) and (sequence is None or order == sequence)
    ]
    return matches[0] if len(matches) == 1 and (stop or sequence is not None) else None


def record(snapshot, key, estimate):
    if snapshot.setdefault(key, estimate) != estimate:
        snapshot[key] = None


def mbta_snapshots(records, targets, calls):
    from gtfs_realtime_pb2 import FeedMessage, TripDescriptor, TripUpdate

    snapshots = {}
    needed_trips = {key[:2] for key in targets}
    for received, payload in records:
        message = FeedMessage.FromString(payload)
        if message.header.incrementality != message.header.FULL_DATASET or received in snapshots:
            raise ValueError("Expected distinct full MBTA Trip Updates snapshots")
        forecasts = snapshots[received] = {}
        for entity in message.entity:
            if entity.is_deleted or not entity.HasField("trip_update"):
                continue
            update = entity.trip_update
            trip = update.trip
            if trip.schedule_relationship != TripDescriptor.SCHEDULED or not trip.trip_id or not trip.start_date:
                continue
            identity = trip.trip_id, date.fromisoformat(trip.start_date).isoformat()
            if identity not in needed_trips or max(message.header.timestamp, update.timestamp) > received.timestamp():
                continue
            for stop in update.stop_time_update:
                if stop.schedule_relationship != TripUpdate.StopTimeUpdate.SCHEDULED or not stop.arrival.HasField("time"):
                    continue
                sequence = stop.stop_sequence if stop.HasField("stop_sequence") else None
                call = unique_call(calls[trip.trip_id], stop.stop_id, sequence)
                if call is not None and (key := (*identity, *call)) in targets and stop.arrival.time >= received.timestamp():
                    record(forecasts, key, stop.arrival.time)
    return snapshots


def entur_versions(records, targets, calls):
    versions = defaultdict(dict)
    needed_trips = {key[:2] for key in targets}
    for received, payload in records:
        message = ET.fromstring(payload)
        for delivery in message.findall(".//{*}EstimatedTimetableDelivery"):
            source_time = delivery.findtext("{*}ResponseTimestamp")
            if not source_time or timestamp(source_time) > received:
                continue
            for journey in delivery.findall(".//{*}EstimatedVehicleJourney"):
                frame = journey.find("{*}FramedVehicleJourneyRef")
                if frame is None:
                    continue
                trip = frame.findtext("{*}DatedVehicleJourneyRef")
                day = frame.findtext("{*}DataFrameRef")
                if not trip or not day or (identity := (trip, day)) not in needed_trips:
                    continue
                recorded = journey.findtext("{*}RecordedAtTime")
                if not recorded or timestamp(recorded) > received:
                    continue
                forecasts = {}
                if journey.findtext("{*}Cancellation") != "true" and journey.findtext("{*}IsCompleteStopSequence") == "true":
                    for stop in journey.findall("./{*}EstimatedCalls/{*}EstimatedCall"):
                        arrival = stop.findtext("{*}ExpectedArrivalTime")
                        if not arrival or stop.findtext("{*}Cancellation") == "true":
                            continue
                        estimate = timestamp(arrival)
                        if estimate < received:
                            continue
                        order = stop.findtext("{*}Order")
                        call = unique_call(calls[trip], stop.findtext("{*}StopPointRef"), int(order) if order else None)
                        if call is not None and (key := (*identity, *call)) in targets:
                            record(forecasts, key, estimate.timestamp())
                timeline = versions[identity]
                if received in timeline and timeline[received] != forecasts:
                    timeline[received] = {}
                else:
                    timeline[received] = forecasts
    return versions


def versioned_lookup(versions, decision, key, coverage):
    receipts, snapshots = versions.get(key[:2], ((), {}))
    index = bisect.bisect_right(receipts, decision) - 1
    if index < 0:
        return None
    received = receipts[index]
    if decision - received > ENTUR_MAX_AGE or not coverage.covers(received, decision):
        return None
    return snapshots[received].get(key)
