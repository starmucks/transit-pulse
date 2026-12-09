# Stage 7 — Arrival predictions on the map

> **Status** — In progress · **Brief** — C6, §§6.7 and 10

## Goal

Use the model trained in Stage 6 in the vehicle and stop cards. A passenger
can read the predicted time, its source and when it was calculated. The
first demo follows one Helsinki vehicle from its forecast snapshot to the
recorded arrival. Telegram covers subscription notifications from Stage 5.

## 7.1 Helsinki ETA replay

- [x] Pin one example from the Helsinki holdout with a versioned prediction,
  an official HSL forecast and schedule plus delay.
- [x] Show the vehicle and the target stop on the map. Show each forecast,
  its source, and the forecast time in the vehicle card.
- [x] Use a replay control to move to the archived arrival and reveal all
  three absolute errors. Keep the forecast snapshot fixed.

The browser reads a compact fixture from the tested Stage 6 model bundle and
the archived quality replay. The first example with both baselines is selected
in source order, independently of forecast error. The replay starts at the
recorded position, then moves directly to the matched arrival event. The
published holdout results provide the aggregate comparison.
[Run the replay](../../web/README.md#helsinki-eta-replay) ·
[Stage 6 holdout results](stage-6.md#published-helsinki-holdout-results)

## 7.2 Vehicle card

- Assemble a point-in-time feature snapshot for a vehicle's current scheduled
  next-stop occurrence. Reuse the versioned Prediction API and feature schema.
- Show a fresh estimate, model version, target stop and update time. Display
  schedule or official estimates with their own labels and freshness.
- Keep an explicit unavailable state for vehicles without a usable snapshot
  or a model enabled for that feed.

The first live implementation is Helsinki. The vehicle card calls the versioned
model on demand from the Processor's next stop and fresh positions in Redis.
It suppresses the forecast while the vehicle is standing at the target stop.
Weather, calendar and previous-position history are pending live inputs.
The checked-in replay remains the three-way comparison with the official ETA.

## 7.3 Stop card

- Show upcoming arrivals with route, time, source and update time. Use official
  predictions where available and applicable.
- Include a Transit Pulse forecast only when the requested stop is the
  upcoming stop occurrence supported by that forecast. Label schedule entries
  and observed arrivals by source and type.
- Check empty and stale data, a mismatch between the stop and target occurrence,
  and a replay clock before a forecast was received.

The stop board shows up to 12 upcoming calls from the active GTFS timetable.
In Helsinki a model prediction can replace the matching trip, service date and
stop sequence when the vehicle's next stop is the selected stop. The decision
uses the receipt clock, a 30-second position age limit and a 2 km search radius.
The card refreshes observed events alongside the board. It switches an expired
model row back to its matching timetable entry while that entry is still upcoming.
The API keeps the timetable available during live forecast failures.

The official forecasts collected in the raw archive remain available for the
replay comparison. The live board currently has GTFS and Transit Pulse sources.

## Stage acceptance

- [x] A vehicle card can show forecasts during replay and reveal the matched
  observation and absolute errors at its recorded time.
- [x] Regular vehicle and stop cards label each forecast source and timestamp
  and handle missing or stale data.
- [x] The demo links to the held-out evaluation alongside the single trip.
