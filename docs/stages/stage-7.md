# Stage 7 — Arrival predictions on the map

> **Status** — Implementation merged, acceptance recorded · **Brief** — C6, §§6.7 and 10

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

- [x] Assemble a point-in-time feature snapshot for the current scheduled
  next-stop occurrence and call the versioned Prediction API.
- [x] Show the Helsinki model estimate, version, target stop and update time.
- [x] Show an explicit unavailable state when the card cannot show a fresh estimate.

The first live implementation is Helsinki. The vehicle card calls the versioned
model on demand from the Processor's next stop and fresh positions in Redis.
It suppresses the forecast while the vehicle is standing at the target stop.
Weather, calendar and previous-position history are pending live inputs.
The checked-in replay remains the three-way comparison with the official ETA.

## 7.3 Stop card

- [x] Show upcoming arrivals with route, time and source, including the update
  time for model forecasts. Show recent observed events separately.
- [x] Use a Transit Pulse forecast only for its matched upcoming stop occurrence.
- [x] Keep the timetable available when the model forecast is stale, unavailable
  or belongs to another occurrence.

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

The archive case is route 71 at Paavalinkirkko. Advancing to the recorded
arrival shows absolute errors of 26 seconds for Transit Pulse, 106 seconds
for schedule plus delay and 31 seconds for HSL Trip Updates. The
[holdout evaluation](stage-6.md#published-helsinki-holdout-results) reports
the aggregate and per-horizon results separately.

The Chrome check opened the vehicle marker, advanced to the observed arrival,
verified the three errors and returned to the original forecast snapshot.

## Closure

- [PR #156](https://github.com/starmucks/transit-pulse/pull/156) merged the
  archive demo and the vehicle and stop cards into `main` at `b817af3`.
- All six PR checks passed, and the
  [merged-commit CI run](https://github.com/starmucks/transit-pulse/actions/runs/48390261954)
  succeeded. Local verification covered 22 web tests and 125 integration
  tests, including the opt-in Helsinki replay with the verified ONNX bundle.
- [v0.7 release notes](../releases/v0.7.md) record the scope and demo steps.
