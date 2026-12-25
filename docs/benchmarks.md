# Benchmarks

Measured numbers only. Each section says what was measured, on which data or machine, how, and when.

## Daily flow profile

What the collector receives over a day, from the raw archive the collector server wrote (stage 1).

**Data:** 2026-10-22 00:00 UTC to 2026-10-29 00:00 UTC: five weekdays (Thu 22, Fri 23, Mon 26, Tue 27, Wed 28) and
one weekend (Sat 24, Sun 25). The first full week after the collector moved to its current server.

**How:**

```
TransitPulse.Ingestor --profile <archive> 2026-10-22 2026-10-29
```

Records per archive hour come from the Parquet row group metadata, bytes from the file sizes; no payload is read.
Hours are shown in each city's local time (daylight saving time ended in Europe on 25.10, and the repeated local hour
counts as one more sample). Every hour of the range counts, and an hour without data counts as zero. The range has
three short collector outages: about 3.5 min around 22.10 07:00 UTC, about 10 s on 23.10 00:04 UTC and 49 s on
24.10 20:49 UTC (a deploy). Each lowers its hour by less than 6 %, and the daily figures by less than 0.3 %.

### Helsinki (HSL): MQTT messages per second

All messages received from `/hfp/v2/journey/ongoing/vp/#`, duplicates included. Average over the days of each type,
and the highest single day for that hour. Local time is Europe/Helsinki.

| Hour | Weekday avg | Weekday max | Weekend avg | Weekend max |
|---|---:|---:|---:|---:|
| 00:00 | 304 | 309 | 330 | 332 |
| 01:00 | 194 | 201 | 253 | 255 |
| 02:00 | 63 | 65 | 169 | 171 |
| 03:00 | 30 | 31 | 121 | 141 |
| 04:00 | 109 | 114 | 78 | 118 |
| 05:00 | 607 | 613 | 200 | 303 |
| 06:00 | 1080 | 1088 | 440 | 521 |
| 07:00 | 1465 | 1474 | 546 | 591 |
| 08:00 | 1531 | 1541 | 615 | 667 |
| 09:00 | 1233 | 1358 | 731 | 812 |
| 10:00 | 1141 | 1208 | 849 | 908 |
| 11:00 | 1190 | 1202 | 947 | 1037 |
| 12:00 | 1228 | 1239 | 981 | 1074 |
| 13:00 | 1283 | 1288 | 991 | 1082 |
| 14:00 | 1417 | 1423 | 999 | 1085 |
| 15:00 | 1523 | 1536 | 981 | 1067 |
| 16:00 | 1536 | 1546 | 979 | 1065 |
| 17:00 | 1430 | 1441 | 925 | 972 |
| 18:00 | 1239 | 1249 | 925 | 957 |
| 19:00 | 1052 | 1062 | 893 | 932 |
| 20:00 | 939 | 949 | 843 | 858 |
| 21:00 | 834 | 842 | 765 | 776 |
| 22:00 | 699 | 708 | 682 | 722 |
| 23:00 | 500 | 515 | 491 | 513 |

- **Peak:** about 1 540 messages/s on weekdays at 08:00 and 16:00; about 1 000/s on weekends, from 11:00 to 16:00
  without a morning peak.
- **Low:** 30/s on weekday nights at 03:00.
- **Per day:** about 81 million messages on a weekday (943/s on average), 57 million on a weekend day.
- Weekdays repeat closely: from 06:00 to 21:00 the highest day is within about 1 % of the average, except 09:00 and
  10:00 (up to 10 %).

Bergen (Entur) and Boston (MBTA) are polled, so their record counts are poll rates (one position response every
15–30 s), not traffic. Their flow is the number of vehicle positions per response; see
[Published positions per city](#published-positions-per-city).

### Published positions per city

What the Ingestor would publish to `positions.raw`: positions per second after normalization and deduplication, the
load the Processor will see. Same data and the same local-time rules as above.

**How:**

```
TransitPulse.Ingestor --profile-positions <archive> 2026-10-22 2026-10-29
```

Every raw position record is decompressed and passed through the same normalizers and `PositionRouter` as the live
pipeline, without Kafka (66 min for the week on a laptop with an Intel Core i7-6700HQ, 16 GB RAM, archive on a
laptop HDD; Release build). Average over the days of each
type.

| Hour | Helsinki weekday | Helsinki weekend | Bergen weekday | Bergen weekend | Boston weekday | Boston weekend |
|---|---:|---:|---:|---:|---:|---:|
| 00:00 | 215 | 235 | 2.1 | 3.7 | 12.6 | 13.1 |
| 01:00 | 142 | 191 | 1.2 | 2.7 | 4.6 | 5.9 |
| 02:00 | 55 | 151 | 3.0 | 2.0 | 0.5 | 1.0 |
| 03:00 | 28 | 109 | 3.0 | 1.3 | 0.3 | 0.2 |
| 04:00 | 81 | 64 | 3.2 | 0.8 | 4.3 | 1.6 |
| 05:00 | 420 | 131 | 8.8 | 1.8 | 21.5 | 8.5 |
| 06:00 | 800 | 296 | 21.2 | 3.9 | 37.7 | 14.1 |
| 07:00 | 1126 | 365 | 32.2 | 5.3 | 43.3 | 16.5 |
| 08:00 | 1178 | 416 | 29.1 | 6.5 | 41.4 | 18.3 |
| 09:00 | 923 | 506 | 19.3 | 7.5 | 34.2 | 19.4 |
| 10:00 | 822 | 601 | 16.3 | 8.9 | 29.2 | 19.9 |
| 11:00 | 862 | 667 | 16.3 | 9.1 | 28.1 | 20.3 |
| 12:00 | 899 | 695 | 17.2 | 9.6 | 29.1 | 21.4 |
| 13:00 | 951 | 699 | 21.6 | 10.1 | 32.2 | 22.5 |
| 14:00 | 1074 | 710 | 29.9 | 9.9 | 38.5 | 22.2 |
| 15:00 | 1178 | 693 | 28.8 | 10.2 | 41.4 | 21.9 |
| 16:00 | 1181 | 694 | 24.5 | 9.7 | 42.9 | 22.4 |
| 17:00 | 1083 | 656 | 17.5 | 9.3 | 43.5 | 22.4 |
| 18:00 | 906 | 651 | 12.8 | 9.0 | 41.0 | 21.6 |
| 19:00 | 764 | 626 | 10.8 | 7.8 | 31.9 | 20.1 |
| 20:00 | 672 | 590 | 9.6 | 6.7 | 24.2 | 18.3 |
| 21:00 | 579 | 520 | 7.9 | 5.9 | 20.9 | 17.1 |
| 22:00 | 474 | 462 | 6.1 | 4.8 | 18.5 | 15.5 |
| 23:00 | 360 | 348 | 4.6 | 3.4 | 15.6 | 13.8 |

- **Helsinki peak:** about 1 180 positions/s on weekdays at 08:00 and 15:00–16:00 (highest single day 1 195/s),
  against about 1 540 messages/s: the deduplicator drops 22–32 % of HSL messages. At 03:00 on weekdays, with no trams
  running, it drops 3 %. Almost all of them are byte-identical copies sent by trams (see
  [HSL repeats](#hsl-repeats)).
- **Bergen:** peak about 32 positions/s at 07:00 on weekdays; 1–2.5 % repeats. SIRI-VM is polled incrementally, so a
  vehicle that reports twice between two polls appears once. The poll interval changed from 15 s to 30 s on
  24.10 20:49 UTC, so the weekday figures mix two days polled every 15 s and three polled every 30 s.
- **Boston:** peak about 43 positions/s from 07:00 to 08:00 and 16:00 to 17:00 on weekdays; 18–25 % of each snapshot
  repeats a position already published (a vehicle that has not reported since the last poll), up to 60 % at night.
- **Three cities together:** about 1 240 positions/s at the weekday peak. This is the sum of the three weekday
  averages for the hours that fall into the same UTC hour (Helsinki 16:00, Bergen 15:00, Boston 09:00–10:00), not a
  measurement of one hour. Helsinki is 95 % of it.

### HSL repeats

Why the deduplicator drops a fifth of the HSL stream: one archive hour at the weekday peak, 2026-10-27 14:00 UTC
(16:00 in Helsinki), 5 542 643 messages. Every message whose vehicle (`oper`, `veh`) and measurement time (`tst`)
repeat an earlier message of the hour is compared with that first copy, byte for byte, payload and MQTT topic. One-off
Python script with pyarrow over the archive file.

| Mode | Messages | Repeats | Share | Byte-identical |
|---|---:|---:|---:|---:|
| tram | 1 598 473 | 1 198 858 | 75.0 % | all |
| bus | 3 461 606 | 10 | < 0.1 % | all |
| train | 330 986 | 29 | < 0.1 % | all |
| metro, ferry | 151 578 | 0 | 0 | — |
| **All** | **5 542 643** | **1 198 897** | **21.6 %** | **all** |

- Trams send each message four times (399 608 of the hour's tram measurements, a few 3 or 8 times); the copies
  arrive 11 ms after the first one at the median, 91 ms at p95. Dropping them loses no data.
- The deduplicator also drops messages older than the vehicle's last position (out of order): 58 045 or 1.05 % of this
  hour, 4.6 % of metro messages; some are copies counted above. `--profile-positions` reports 22.3 % dropped for this
  hour, against a weekday average of 22.5 % for 16:00.
- Metro sends a new fix with a millisecond `tst` and, in between, about one message a second that repeats known
  coordinates with a whole-second `tst`: of 144 006 accepted metro messages, 26 483 bring new coordinates (98 % of them
  with milliseconds) and 117 523 do not. So speed computed between consecutive messages is not meaningful.
- Dropping metro's 7 007 out-of-order messages (95 % with a whole-second `tst`) loses almost nothing: 5 836 repeat the
  last accepted coordinates, 842 earlier ones, 260 reach the stream in a later message, and 69 (0.05 % of the mode's
  messages) are lost.

### HSL vehicle identity

[HSL documents](https://digitransit.fi/en/developers/apis/5-realtime-api/vehicle-positions/high-frequency-positioning/)
that `operator_id/vehicle_number` in the MQTT topic uniquely identifies a vehicle, while the payload's `oper` is the
operator running the trip, which differs under subcontracting. Measured on the same hour with a one-off Python script:

- 1 342 vehicles by topic, 1 337 ids by `oper`/`veh`. Five of those ids each cover two vehicles (`oper` 17, owners 17
  and 20): 32 830 messages, 0.6 %. The two buses behind `17/18` were 8.6–17.1 km apart (median 11.5 km), comparing
  messages at most 1 s apart.
- `oper` differs from the owner in 20.6 % of messages, mostly `oper` 6 on vehicles of owner 18.
- Identifying vehicles by topic adds 202 positions to the hour's 4 272 223 that the deduplicator passes on (0.005 %),
  so the position counts above, measured with `oper`/`veh`, stay valid.

### Plausibility filter

The rule behind `VehicleTrack`: a move is a jump when it is over 200 m and over 60 m/s, measured from the time the
vehicle's current coordinates were first reported. A jump is set aside, and the next position decides whether it was a
glitch or a real move. A one-off Python simulation of the rule over three HSL archive hours, after deduplication, with
vehicles identified by topic. Not yet measured for Bergen and Boston.

| Hour (UTC) | Positions | Dropped | Longest run of drops | Accepted again, p95 |
|---|---:|---:|---:|---:|
| Tue 2026-10-27 14:00 | 4 272 425 | 82 (0.0019 %) | 3 | 2.0 s |
| Fri 2026-10-30 06:00 | 4 175 317 | 122 (0.0029 %) | 2 | 3.4 s |
| Sun 2026-11-01 12:00 | 2 293 584 | 72 (0.0031 %) | 1 | 2.9 s |

- Trains cause 59–80 % of the drops (48, 97 and 56 an hour), at most 0.03 % of train positions.
- No vehicle was still being dropped at the end of an hour. The longest wait for the next accepted position was 37.8 s,
  which includes the vehicle's own silence.
- The distance condition matters: on the first hour, 1 188 consecutive moves exceed 60 m/s, and only 88 of them are over
  200 m. In those 88, the vehicle stayed at the new place 65 times, so a filter that only compared with the last accepted
  point would keep rejecting it.

The real pipeline gives the same result. Replaying 2026-10-27 14:00 UTC through the Ingestor and the Processor on
2026-11-05: 4 272 425 positions, 82 impossible jumps, 0 out of order, 0 unreadable, 4 272 343 published.

### Processor throughput

**How:** one archive hour (2026-10-27 14:00 UTC, HSL) was replayed into separate topics, then a Release build of the
Processor read all of it with a new consumer group. The speed is the growth of its output topic, sampled every 5 s, without
the first and last samples. One process on a development PC, with Redpanda in Docker limited to one core and 1 GB.

| | Result |
|---|---:|
| Speed | **about 115 000 messages/s** (3 619 311 in 31.5 s) |
| CPU | 102 % of one core |
| Peak working set | 215 MiB |

- One loop on this machine is about ten times the 12 000 positions/s used later as the replay comparison rate.
- This stage of the Processor only filters and republishes. Matching, stop detection and bunching will take a share of this.

**Live, 2026-11-05 08:53–08:58 UTC, all three cities, Debug build, not the peak:**

| | Result |
|---|---:|
| Input | 869 positions/s |
| Time from `positions.raw` to being read | p50 23 ms, p95 36 ms, p99 44 ms (medians of 30 samples; the highest p95 was 46 ms) |
| Unread messages at the last sample | 0 |
| CPU, working set | 10.7 % of one core, 85 MiB |
| Dropped as impossible jumps | 6 of 260 465 |

The time counts from the moment the Ingestor handed the message to its Kafka client, so it includes that client's batching
(20 ms) and leaves out the source and the Ingestor's own work before that.

### Live Processor lag ≥ 1 h (task 2.11)

**When:** Saturday 2026-11-21 19:45–20:50 UTC (21:45–22:50 Europe/Helsinki), Release AppHost on the development PC
(Docker Desktop / WSL2), Ingestor `full` + Processor + Worker. Fresh Redpanda and Redis volumes (previous group offsets
without a checkpoint fail-closed per ADR-0014). Not a weekday peak — Helsinki evening Saturday; input is lower than the
morning weekday hour used elsewhere in this file.

**How:** `dotnet-counters collect` on `TransitPulse.Processor` for 65 minutes (`lag_time` percentiles every 5 s);
once a minute, `rpk group describe transitpulse-processor` for end−committed lag on `positions.raw` and the Processor
working set. Steady-state numbers drop the first ~10 minutes of warm-up.

| | Result |
|---|---:|
| Accepted positions (median of 5 s rates) | **~500 /s** (max ~940 /s) |
| `lag_time` p50 (median of samples) | **28 ms** |
| `lag_time` p95 (median / p95 / max of samples) | **41 / 81 / 167 ms** |
| Kafka group lag (messages, steady) | min 13, p50 ~1 400, p95 ~2 500 (≈ one 5 s commit window at this rate; not growing) |
| CPU | **~9.5 %** of one core (p95 11 %) |
| Working set | **231–271 MiB** (peak) |

- Stage target: `lag_time` p95 &lt; 1 s and lag not climbing. Met on this window.
- Group lag stays on the order of `Kafka:CommitInterval` (5 s): the metric `transitpulse.processor.lag` was ~0 on
  partitions while offsets still showed up to a few thousand uncommitted messages — same check the stage asks for.
- The later [three-city live peak](#three-city-live-peak) measured the weekday window.

### Archive copy during the morning peak, 2026-11-05

Copying the archive from the collector server with three parallel transfers, started at 05:41 UTC, ran into the Helsinki
morning peak and cost part of the HSL stream. Compared with the same hours a week earlier, read from the archive:

| Hour (UTC) | Records | Points at 1 per 10 s per vehicle |
|---|---:|---:|
| 06:00 | 3 355 855 of 5 591 876 (60 %) | 293 404 of 437 275 (67 %) |
| 07:00 | 3 748 455 of 4 891 318 (77 %) | 296 100 of 370 283 (80 %) |

- Records began arriving late at 06:05 (p95 18 s against 0.5 s), before the first disconnect at 06:16. The rate then fell to
  3 % of normal in the worst 5 minutes (06:50), with 256 s of silence, the longest of the incident.
- Idle CPU on the server fell from about 85 % to 0–5 %, with system time at 72 %. `kcompactd` took a whole core with free
  memory and no reclaim. After the copy stopped at 06:54 the server recovered within minutes, and the rate reached 99 % at
  07:25. A restart of the collector at 07:08 cost another dip (24 % at 07:10).
- Every vehicle stayed visible in every 5-minute window. The stop events feed `hsl-stop` kept 94–97 % of the previous day.
- A separate connection from another machine was also closed by the broker once in 4.5 minutes at about 07:22, so the source
  may have contributed. This cannot be separated.
- Since then: proactive compaction is off; the copy pauses when idle CPU falls below 40 %. The same copy tool then moved
  3.22 GiB in 19:39 during the day (2.8 MiB/s), with 3 pauses and no disconnects.

The window 2026-11-05 06:05–07:30 UTC is left out of model training and evaluation.

### Archive volume per day

Parquet with zstd, as stored on the collector server. MiB per day, average of the days of each type.

| Feed | Weekday | Weekend |
|---|---:|---:|
| `hsl` (positions, MQTT) | 2 762 | 1 783 |
| `entur-sky-et` (predictions, SIRI-ET) | 267 | 101 |
| `mbta-tu` (predictions, GTFS-RT) | 104 | 59 |
| `hsl-tu` (predictions, GTFS-RT) | 97 | 49 |
| `entur-sky-vm` (positions, SIRI-VM) | 78 | 29 |
| `mbta-vp` (positions, GTFS-RT) | 34 | 20 |
| `mbta-alerts` | 2.4 | 2.4 |
| `hsl-alerts`, `entur-sky-sx`, `weather` | < 0.1 | < 0.1 |
| **Total** | **3 343** | **2 043** |

About 2.9 GiB (3.1 GB) a day over a week, or about 87 GiB (94 GB) a month; HSL positions are 83 % of it. `entur-sky-vm` was polled
every 15 s until 24.10 20:49 UTC and every 30 s after, so its weekday figure mixes both rates.

## HSL stop events feed

HSL's own stop events (`arr`, `ars`, `pde`, `dep`, `pas`, `wait`), collected as feed `hsl-stop` since 2026-11-02
09:10 UTC over a second MQTT connection: the reference for arrival detection (stage 2, task 2.1). The week above ended
before the feed started, so its tables do not include it.

### Volume

**Data:** Tue 2026-11-03 00:00–24:00 UTC, the first full day. **How:** records from the collector's log of closed
archive files, bytes from the file sizes.

| Feed | Records | MiB | Bytes per record |
|---|---:|---:|---:|
| `hsl-stop` | 2 386 848 | 126.9 | 56 |
| `hsl` | 81 246 690 | 2 757.5 | 36 |

- `hsl-stop` adds 2.9 % of the records and 4.6 % of the bytes of `hsl`. All feeds together: 3 474 MiB that day.
- 27.6 events/s on average, 45/s at the peak hour (06:00 UTC), 0.27/s at the lowest (01:00 UTC).
- On 04.11, the hours from 03:00 to 16:00 UTC are within 3 % of the same hours on 03.11.

### Collector memory

**How:** `sar -r` on the collector server, one sample every 10 minutes; the highest "memory used" of each day, without
page cache. The feed has run since 02.11 09:10 UTC; 04.11 covers the day up to 17:30 UTC.

| Days | Highest memory used | Lowest memory available |
|---|---:|---:|
| 27.10–01.11, without `hsl-stop` | 1 053–1 088 MiB | 628–675 MiB |
| 02.11–04.11, with `hsl-stop` | 1 061–1 084 MiB | 646–665 MiB |

- The second connection did not raise the daily peak, including the hours of Boston's evening peak (about 23:00 UTC).
- The process's own memory is a sawtooth, so one reading says little: on 04.11 at about 17:20 UTC, `anon` read 609 and
  653 MiB and `RSS` 666 and 745 MiB within minutes, at the same traffic.
- In the 56 hours after the deploy: no restarts, no out-of-memory kills, 53 s of memory pressure in total.

## Source delay

How old a record is when the collector receives it: receive time minus the time the source gives. This is the floor of
any "source to map" latency, before any of our processing.

**Data:** the archive hour 2026-11-04 16:00 UTC. For the MQTT feeds, 20 000 consecutive messages from the middle of the
hour. **How:** a one-off Python script with pyarrow over the archive files. The server's clock is NTP-synchronized.

| Feed | Source time | Records | p50 | p95 | p99 | Max |
|---|---|---:|---:|---:|---:|---:|
| `hsl` (`vp`) | `tsi` | 20 000 | 0.55 s | 1.16 s | 2.15 s | 19.5 s |
| `hsl-stop` | `tsi` | 20 000 | 0.47 s | 9.53 s | 31.0 s | 4 815 s |
| `entur-sky-vm` | `RecordedAtTime` | 54 991 | 9.22 s | 27.3 s | 32.6 s | 42.3 s |

- `tsi` is in whole seconds, so the HSL figures read up to 1 s high.
- `hsl-stop` events can arrive late (here up to 80 minutes), so comparing with them has to use the event's time, not
  the receive time.
- The `entur-sky-vm` age includes the wait for our next poll, every 30 s. Boston is not measured here.

## GTFS snapshot check

Reading and checking whole schedule snapshots with `GtfsSnapshotCheck.Run` (stage 2, task 2.2): every file streamed
from the zip once, references checked as rows arrive.

**Data:** every snapshot the collector archived from 2026-10-21 to 2026-11-01: HSL 10, MBTA 4, Entur (Bergen) 21.
**How:** a one-off console (Release build, workstation GC) per snapshot, zip read from a local HDD on the development
PC; time is wall clock of the whole check, memory the process peak working set. Measured 2026-11-02.

| Feed | Snapshots | Valid | `stop_times.txt` rows | Other large files | Time | Peak working set |
|---|---|---|---|---|---|---|
| HSL | 10 | 9 | 10.7 M (959 MB unpacked) | 381 k trips, 468 k shape points | 8.9–27.5 s | 79–99 MiB |
| Entur (Bergen) | 21 | 21 | 3.8 M | 158 k trips, 3.8 M shape points | 5.4–42.3 s | 67–75 MiB |
| MBTA | 4 | 4 | 2.9 M | 114 k trips, 387 k shape points | 2.4–4.3 s | 53–54 MiB |

- The one rejected snapshot is HSL's export of 2026-10-27 02:30 UTC (654 kB instead of ~60 MB): rejected in 0.3 s with
  the single problem `routes.txt: the file is empty, without a header row`.
- Times vary up to eightfold for the same feed: the zip is read from a spinning disk with a cold or warm cache, so the
  range shows the disk more than the parser. Memory does not depend on file size: rows are streamed, only id sets stay.
- MBTA's 7 one-stop shuttle templates (`…-sample`, service `canonical` that runs on no day) failed the first version of
  the "at least 2 stop times" rule; the rule now applies to trips of services that run on at least one day.

## GTFS import

Importing whole snapshots into Postgres with `GtfsImporter` (stage 2, task 2.3): binary `COPY` into a new partition per
snapshot, checked in the same pass, primary keys, `ATTACH`, switch to active (ADR-0008).

**How:** the Worker (Debug build) on the development PC, one feed at a time, zip read from a local HDD; Postgres is the
AppHost's `timescale/timescaledb-ha:pg17.11-ts2.30.2` container (`--memory=1g`, Docker Desktop on WSL 2). Time is the
Worker's own measurement of `ImportAsync`; size is `pg_total_relation_size` of the snapshot's partitions. One run per
row, measured 2026-11-02.

| Feed, snapshot | `stop_times` rows | Primary key built | Time | Size in Postgres | of it `stop_times` |
|---|---|---|---|---|---|
| HSL 2026-10-31 14:33 | 10.67 M | during the copy | 128.7 s | 1806 MB | 869 MB table + 799 MB index |
| HSL 2026-10-31 14:33 | 10.67 M | after the copy | 131.3 s | 1507 MB | 869 MB table + 516 MB index |
| Entur (Bergen) 2026-11-01 14:34 | 3.80 M | during the copy | 73.5 s | 1237 MB | — |
| MBTA 2026-10-31 02:32 | 2.89 M | during the copy | 28.4 s | 361 MB | — |

- Building the key after the copy (the code since then) does not change the time but makes the indexes ~35 % smaller:
  one sorted build fills B-tree pages, random inserts leave them about two-thirds full.
- The import is 5–7 times slower than the check alone (HSL ≤ 28 s, above): the time goes into writing rows, not into
  reading the zip or into index maintenance. Where exactly (row writes and WAL, ~100 M per-value writes on the client,
  the container's memory limit) is not measured yet.
- Postgres holds ~25–30 times the zip size: text keys (`trip_id`, `stop_id`) repeat in every `stop_times` row and its
  index. While a feed switches versions both are on disk (HSL ~3 GB today).
- A snapshot whose file is already active is skipped by its SHA-256 without reading the zip; the broken HSL export of
  2026-10-27 02:30 is rejected with the same single problem as the check alone and is not read again by the Worker.

## HSL location source

Where the coordinates of an HFP `VP` message come from (field `loc`), stage 2, task 2.6. Archive hour 2026-11-04 06:00 UTC
(08:00 in Helsinki, weekday peak), 5 579 194 `VP` messages, 5 536 948 of them with coordinates; repeats not removed;
ferries (888 `GPS` positions) left out of the table.

| Mode | `GPS` | `DR` (dead reckoning) | `MAN` | `ODO` |
|---|---:|---:|---:|---:|
| Bus | 3 352 660 | 39 846 | 1 603 | 7 298 |
| Tram | 1 585 869 | 5 188 | 0 | 0 |
| Metro | 0 | 0 | 239 639 | 0 |
| Train | 292 971 | 496 | 0 | 10 490 |
| **Share of positions** | 94.50 % | 0.82 % | 4.36 % | **0.32 %** |

- **`ODO` is the next stop, not the vehicle.** While GPS is lost, the message carries the coordinates of the stop the
  odometer counts towards (`stop` field), unchanged for 10–20 s, then the next stop's. Bus `12/1325` on trip 4736: its `ODO`
  positions ran up to 1.3 km ahead, along the route, of its next GPS fix, under 30 s later; the archive got them about 2 min after
  their `tst`. Kept, they would place a vehicle at a stop it has not reached, push its distance along the route forward,
  and fake an arrival. The Ingestor drops them as `not_measured`.
- Another 39 000 `ODO` messages an hour have no coordinates at all; they count as `not_measured` too, no longer as
  `bad_location`.
- **`MAN` is how the metro reports**, all of it: dropping every location that is not `GPS` would remove the metro. `DR` and
  `MAN` stay; their offsets from the trip's line are measured with route matching (task 2.6).

## Trip lookup

How many HSL positions find their GTFS trip by route, direction, service day and first departure (stage 2, task 2.5).

**How:** a one-off Python simulation of `TripSchedule`, not yet the real pipeline. Every archive hour from 2026-10-21 20:00
to 2026-11-05 07:59 UTC: 354 files, 1 070 420 116 records, every 10th read, duplicates not removed. Each hour uses the
latest snapshot that existed when it started (the broken export of 2026-10-27 skipped; snapshots up to 3 days old), and
the service days are today ± 1 in Helsinki. The base is 106 542 682 sampled positions with a trip descriptor; 505 951
placeholder journeys are outside it.

| Result | Share of positions |
|---|---:|
| Found by `route_id` | 97.556 % |
| Found by route variant (start of `trip_id`) | 1.991 % |
| **Found** | **99.547 %** |
| Route unknown | 0.411 % |
| Ambiguous | 0.036 % |
| Trip exists, its service does not run that day | 0.005 % |
| No such departure | 0.000 % (355) |
| Service day not held | 0.000 % (97) |

- **Worst hour:** 95.50 % (2026-10-31 09:00); none of the 353 files with at least 1 000 sampled positions is below 95 %.
- **Variants are a night effect:** 0.00 % of positions in the 13:00 UTC hour, 24.94 % at 02:00, 11.08 % at 23:00.
- **Snapshot age did not show:** over snapshots up to 3 days old, one journey (`31M1`, 355 positions) had no such
  departure. The change to winter time on 2026-10-25 did not show either (99.79 % that day).
- **Ambiguous** is six routes (`1006`, `1003`, `1010`, `1004`, `1002`, `1008`); most of it is one journey each weekday
  on `1006` and `1003`.

Unknown route codes, none of them in any of the 11 snapshots. The description comes from MQTT topics in one archive hour
per code, except the last row:

| Code | Sampled positions | Seen on | What runs |
|---|---:|---:|---|
| `1009TX` | 162 148 | 15 days | Trams, headsign "Ei linjalla" (not in service), `desi` 000 |
| `1012 8` | 122 420 | 1 day (10-31) | Trams, headsign "KOEAJO" (test run) |
| `1013E` | 72 874 | 7 days | Trams, "Ei linjalla", `desi` 000 |
| `1011 8` | 49 687 | 1 day (10-31) | Trams, "KOEAJO" |
| `6918` | 15 521 | 6 days | One bus, headsign "Hirsala" |
| `6919` | 14 841 | 5 days | Not seen in the hour checked |
| `1012 4`, `7455A` | 615 | 1 day each | Not checked |

- The four tram codes are 93 % of the unknown positions. Without them 99.93 % of positions find their trip.
- These positions correctly stay without a trip, so they produce no stop events or training labels. Their `RouteId` is
  still not a line: anything grouping by line has to use the route of the found trip.

**The real pipeline.** Two hours replayed through a Release build of the Ingestor and the Processor, on separate topics and
a new group, each with its own snapshot in Postgres. Counts come from the metric `transitpulse.processor.trips`.

| Result | Wed 2026-11-04 06:00 UTC | Thu 2026-11-05 00:00 UTC |
|---|---:|---:|
| Accepted positions | 4 309 033 | 181 585 |
| Found | 4 295 429 | 129 727 |
| Route unknown | 6 807 | 0 |
| No departure | 1 038 | 0 |
| Ambiguous | 1 751 | 0 |
| No trip descriptor (parked vehicles) | 4 008 | 51 858 |
| **Found, of positions with a descriptor** | **99.78 %** | **100 %** |

- A whole-hour simulation with the Ingestor's filters gives the same count on every row, except that it also counts the
  positions the Processor drops as impossible jumps (99 and 2).
- These shares are higher than the 99.55 % above because deduplication removes the repeats that trams send.

**Memory and lookup, the same runs:**

| | Result |
|---|---:|
| Runs held, three service days | 71 125 and 71 616 |
| Managed memory of the schedule | at most 14.8 MiB (one reading, includes warming up the database client) |
| One lookup of an ambiguous route, Release | 242 ns |
| Processor idle with the schedule, working set | 76 MiB |
| Processor peak during the replay, working set | 102 and 114 MiB |

Only the first departure of each run was loaded then. Shapes are measured below ("Shapes in the schedule"); stops come
with task 2.7.

**Reading the schedule.** The same query first took 1.3–24.5 s, and one read failed at the default 30 s timeout without a
single row. `EXPLAIN (ANALYZE, BUFFERS)` showed why the time moved: once statistics exist, the planner may look up the first
stop of all 375 292 trips of the snapshot and only then pick the 71 616 wanted. The 30 s itself was not reproduced with the
plan in hand (9.9 s at most in that run), so the plan is the measured cause of the spread, not proof of that one failure.

The query now fixes the order with `MATERIALIZED` and has a 120 s timeout. A new snapshot imported over an old one, then read
through autovacuum and after a manual `ANALYZE`:

| Reads | Failed | Fastest | Median | Slowest |
|---:|---:|---:|---:|---:|
| 16 | 0 | 1.33 s | 2.80 s | 9.78 s |

All on a development PC, Postgres in Docker. A read touches about 40 000 blocks, so a slow disk with a cold cache will take
much longer; this has not been measured on the target server.

### Shapes in the schedule

Task 2.6 loads each run's shape with the schedule: the runs query also returns `shape_id`, and a second query in the same
transaction reads the points of those shapes. HSL snapshot 4, service days 2026-11-07 to 2026-11-09 (Saturday to Monday),
development PC, Postgres in Docker, warm cache.

| | Before (`main`) | With shapes |
|---|---:|---:|
| Runs | 57 010 | 57 010 |
| Runs query, `EXPLAIN ANALYZE`, alternating, 3 runs each | 4.95 s (first, colder), 1.82, 1.50 s | 2.63, 1.50, 1.47 s |
| Runs query plan | | identical, node by node (`EXPLAIN (COSTS OFF)` diff) |
| Shapes / points read | | 982 of 1 233 / 370 162 of 468 449 |
| Points query | | 163–182 ms, primary key index scan, no sort, ~7 000 buffers |
| Whole read through `TripScheduleReader`, Release, after a warm-up | 1.38–1.60 s | 2.06–2.29 s |
| Managed memory held by one schedule | 10.7 MiB | 19.7 MiB |

- **Memory matches the arithmetic:** 370 162 points × 24 bytes (latitude, longitude, distance along, all `double`) is
  8.5 MiB, plus one reference in each run; 9.0 MiB measured. Points take up to 1 355 per shape, 377 on average.
- **`double` stays:** `float` coordinates would save under 3 MiB, at ~0.4 m precision. Not worth a second look while the
  whole schedule is under 20 MiB.
- **The extra 0.6 s is on the client,** not in Postgres (the points query takes 0.17 s): one `shape_id` string per point
  and a copy of each run. A background read once a day; left as is.
- Measured with a throwaway console program holding each loaded schedule, heap measured after a full collection.

### Stops in the schedule

Task 2.7 gives each run its stops placed on its shape (`StopPattern`). Runs through the same stops on the same shape share
one pattern, so two queries follow the shapes in the same transaction: a key per trip (an `md5` of its stop ids in order),
then the stops of one trip per pattern. Same snapshot, days and machine as above; Release, after a warm-up, `main` and the
branch alternated.

| | Before (`main`) | With stops |
|---|---:|---:|
| Runs / with stops | 57 010 / — | 57 010 / 57 010 |
| Patterns / stops placed / stops farther than 50 m from the line | | 982 / 28 986 / 0 |
| Whole read through `TripScheduleReader`, 8 reads | 2.16–2.57 s | 4.01–4.34 s |
| Stops of the 982 patterns, primary key index scan | | 0.13–0.28 s |

**The key query decides the time.** Two forms, same 57 010 keys:

| Form | Blocks read | Sort on disk | Execution in Postgres | Client, warm cache |
|---|---:|---|---:|---:|
| `GROUP BY trip_id` over `trip_id = ANY(...)` | 96 529 | yes, ~70 MB | 4.77 s | 4.26–5.06 s |
| `unnest` + `LATERAL` per trip through the primary key | 10 861 | no | 2.39 s | 3.94–5.79 s |

- The `GROUP BY` form scans the snapshot's whole `stop_times` partition (10.7 million rows, 9 million filtered out) and
  sorts the 1.6 million kept on disk; with it the whole read took 8.29–11.23 s. The reader uses the `LATERAL` form.
- Warm, the two are close; cold, blocks read decide, and the server's disk reads ~4 MB/s cold. Not measured there.
- If the read is still slow on the target server (stage 8), the key can be computed once per snapshot at import, as a
  column of `gtfs.trips`, leaving the read only the 0.13–0.28 s of the patterns' stops.
- **Memory:** `GC.GetTotalMemory` gave 18.2 and 22.1 MiB for the whole schedule in two runs and nothing usable for
  `main`, so the size is by arithmetic: 28 986 stops at ~70 bytes (the struct and its `stop_id` string) ≈ 2 MiB, plus a
  reference in each run, over the 19.7 MiB above.
- **`shape_dist_traveled` is not used:** in kilometres for HSL, metres for Entur, absent for MBTA (all three snapshots
  checked), and for HSL metro it parts from the published shape by up to 275 m while every station lies within 17 m of
  the line (`StopPatternTests`).

### Stop times in the schedule

Task 2.8 loads the arrival and departure seconds of every active GTFS trip. They cannot live in the shared `StopPattern`:
two runs through the same stops may have different running times. One `StopTimetable` belongs to a GTFS `trip_id` and is
shared only by its calendar instances.

**Measurement:** HSL snapshot 4 (2026-10-31 14:33), service days 03–05.11, Release build, Postgres in Docker with a warm
cache. The 71 125 runs loaded in 10.23–10.39 s; the schedule held 67.5 MiB of managed memory after a full collection.
The extra query uses one primary-key range scan per trip and returns about 1.6 million calls. A first representation with
two `int?` fields used 82.9 MiB; storing missing values as zero and present seconds as seconds plus one reduced the same
measurement by **15.4 MiB**. The 30 s startup wait still covers this development-PC measurement; a cold read on the target
server was outside this development-PC measurement.

## Route matching

How HSL positions are placed on their trip's line by `RouteProgress` (stage 2, task 2.6; ADR-0011).

**How:** a throwaway console program running archive hours through the real `VehicleTrack`, `TripSchedule` and
`RouteProgress`, not yet the whole pipeline. Positions as the Ingestor builds them (`loc` `ODO` dropped, duplicates by
vehicle and time removed), HSL snapshot 4, service days of the hour ± 1. 14 hours chosen to cover the week: Saturday
31.10 10Z and 23Z, Sunday 01.11 12Z and 08.11 12Z, Monday 02.11 00Z, 04Z, 06Z, 10Z, 14Z, 18Z, 21Z, Tuesday 03.11 15Z,
Wednesday 04.11 06Z, Thursday 05.11 14Z. 38 933 758 positions with a found trip and a shape, 25 922 trips.

**Why re-anchoring:** with the window only (off route beyond 50 m, 30 m of noise behind, 60 m/s + 100 m ahead), 18 251
positions of 04.11 06Z (0.42 %, a quarter of all off route) lay on the line but outside the window, in 222 trips: the
first position of the trip had landed on the wrong pass (a terminal loop, metro jumps).

Two re-anchoring rules compared: *any three* — three positions in a row on the line but outside the window place the
vehicle anew; *forward* (ADR-0011) — the three must also have moved forward along the line by more than 30 m from their
rearmost point, a trip's first position goes on the first pass of the line within 50 m, and the window does not grow while
the vehicle is seen on the line outside it.

| Mode | Positions | On route, any three → forward | Off route | Outside window, forward | Re-anchors back, any three → forward | Re-anchors forward, forward |
|---|---:|---:|---:|---:|---:|---:|
| Bus | 30 379 865 | 99.60 → 99.51 % | 0.40 % | 0.094 % | 1 059 → 333 | 99 |
| Tram | 4 132 850 | 99.32 → 98.69 % | 0.66 % | 0.647 % | 286 → 112 | 37 |
| Train | 2 767 164 | 89.69 → 89.18 % | 10.25 % | 0.570 % | 660 → 25 | 126 |
| Metro | 1 646 203 | 98.92 → 98.58 % | 0.87 % | 0.556 % | 548 → 12 | 553 |
| Ferry | 7 676 | 88.87 % | 11.13 % | 0 | 0 | 0 |
| **All** | 38 933 758 | **98.83 → 98.65 %** | 1.15 % | 0.206 % | **2 553 → 482** | 815 |

Per trip, comparing the two rules:

- **Repeated steps back** (209 trips: 84 buses, 52 metro, 38 trains, 35 trams): with *any three* the distance went
  back again and again, ~100 m each time (30 m of noise + 50 m off route + the fixes of the row). Traced: train `90/6090`
  on `3001R` kept its journey after the run and drove back along the line for 7 min; the distance went back 32 times.
  With *forward* it keeps the distance it reached; the 209 trips have 94 steps back left.
- **A single step back mid-trip** (678 trips: 480 buses, 135 metro): *any three* moved the distance back 45–110 m once;
  *forward* does not. Not traced one by one; the metro is known to repeat old fixes ("HSL repeats").
- **Arriving at the terminal along the line's loop** (368 trips, mostly buses and trams): the first fixes are near the
  loop, 110–280 m along and farther than 50 m from the line's start, so the first pass cannot help. *Forward* places the
  vehicle anew only when it moves off: 120 of them wait over a minute at the first stop. Stop events (task 2.7) will show
  whether first departures are lost.
- **A street the line drives both ways, passes flipping** (39 trips, 0.15 %): the nearest pass changes from fix to fix
  and either rule re-anchors back and forth. Not solved; needs the direction of travel.
- **Jumps ahead** (mostly metro, +200 to +850 m): positions that jump past the window after standing still. Re-anchored
  forward, and counted, since the window no longer grows while the vehicle is seen on the line; before that the growing
  window took many of them silently.
- **A single fix 30–100 m past the drivable distance** is taken, and a step back follows within a minute: 33 times in
  14 hours. A 30 m margin instead of 100 m prevents that (2 left), but metro positions outside the window rose from 0.56 %
  to 2.11 % and metro re-anchors from 565 to 4 661, so the margin stays at 100 m.
- The fall in "on route" is positions that the false steps back used to count as on the line; they are outside the
  window now.
- Trains are 10 % off route under both rules: wide station tracks (offsets of 50–58 m at stations) and journeys kept
  after the run. Left to the off-route threshold per mode.

**The real pipeline.** Wednesday 2026-11-04 06:00 UTC replayed through Release builds of the Ingestor and the Processor
(rule *forward*), on separate topics and a new group; counts from the metrics `transitpulse.processor.route` and
`transitpulse.processor.reanchors`, collected with `dotnet-counters`.

| | Pipeline | Simulation of the same hour |
|---|---:|---:|
| Positions published / with a found trip | 4 293 983 / 4 280 320 | — / 4 312 099 |
| On route | 4 214 318 (**98.46 %**) | 98.44 % |
| Off route | 55 884 (1.31 %) | 1.30 % |
| Outside window | 10 118 (0.24 %) | 0.26 % |
| Re-anchors back / forward | 44 / 131 | 46 / 124 |
| Processor speed, trip lookup and route matching | about 100 000 messages/s (5-second samples, first and last left out) | |

- The simulation reads 0.7 % more positions, since its deduplication is simpler than the Ingestor's.
- The filter alone ran at about 115 000 messages/s on another hour ("Processor throughput"); the two hours differ, so this
  is no measure of what matching costs, only that the loop stays far above the C2 target of 12 000 positions/s.

## Stop detection against HSL

How closely `StopDetector` reproduces HSL's own stop events (stage 2, task 2.7). The scored window is Wednesday
2026-11-04 06:00–07:00 UTC, the weekday morning peak. HSL GTFS snapshot 4 (2026-10-31 14:33) supplies the trip shapes and
stops.

**How:** a Release benchmark passed every raw `hsl` record received from 05:50 to 07:10 through the real
`ArchiveReader`, `HslPositionNormalizer`, `PositionMessage` JSON boundary and `PartitionState`. The extra ten minutes on
each side warm up and finish vehicle state; only events whose event time is in the scored hour count. This read 7 388 477
raw records, normalized 7 312 422 positions and accepted 5 675 748 after the Processor's ordering and jump checks;
5 656 204 accepted positions found one scheduled trip. It completed in 7 min 26 s on the development PC.

The reference read `hsl-stop` records received from 04:00 to 10:00, so an event in the scored hour could arrive up to
three hours late. Events are compared by their own `tst`, never their receive time. The vehicle owner and number come from
the MQTT topic; the body supplies the trip descriptor and stop. A stopped call gives an arrival at `ars` and a departure
at `dep`; a chain containing `pas` gives one pass event. Of 823 754 raw reference records in the six-hour receive window,
822 406 parsed and resolved to one trip; unresolved records are outside the denominator.

Events are paired one-to-one by vehicle, resolved GTFS trip, stop, kind and time, in order, at most 120 s apart. Pairing
also sees two minutes outside the scored hour so an event at a boundary is not called missing or extra. **Found** is paired
reference events divided by reference events; **extra** is unpaired detected events divided by detected events. The signed
error is ours minus HSL; p95 uses its absolute value.

| Kind | HSL reference | Matched | Found | Detected | Extra | Extra share | Median signed | p95 absolute |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Arrival | 30 988 | 27 758 | 89.58 % | 28 473 | 718 | 2.52 % | +0.90 s | 2.37 s |
| Departure | 29 674 | 28 070 | 94.59 % | 28 807 | 750 | 2.60 % | −2.41 s | 9.96 s |
| Passed | 12 442 | 12 099 | 97.24 % | 14 447 | 2 343 | 16.22 % | −4.68 s | 9.35 s |
| **All** | **73 104** | **67 927** | **92.92 %** | **71 727** | **3 811** | **5.31 %** | **−1.56 s** | **7.95 s** |

- The median offsets reproduce the six reviewed fixtures (+0.9 s arrivals, −2.3 s departures, −4.7 s passes). HSL's
  stop radius ends farther past the stop than the detector's 30 m along-route zone, so departure and pass events are
  earlier by design.
- Time accuracy is consistent once an event is paired: the overall absolute p95 is below 8 s. Coverage, not timing, is
  the main remaining question: 10.42 % of HSL arrivals are not paired.
- Passes have the opposite shape: 97.24 % of HSL passes are found, but 16.22 % of detected passes have no paired HSL
  pass. The call-level comparison below separates a genuinely unpaired call from the same call classified differently.

### Stopped versus passed calls

An arrival and its departure are one stopped call, not two independent decisions. A second comparison therefore joins
our `Arrival` and `Departure`, represents an HSL stopped chain by `ars/pde/wait/dep`, and pairs calls by vehicle, trip,
stop and overlapping time regardless of their classification. This tests the suspected `stood` → `passed` confusion
directly; it uses the same hour and 120 s boundary allowance as the event table.

| Mode | HSL class | Reference calls | Ours stood | Ours passed | Missed | Found |
|---|---|---:|---:|---:|---:|---:|
| All | Stood | 30 995 | 29 031 | 1 228 | 736 | 97.63 % |
| All | Passed | 12 442 | 221 | 12 099 | 122 | 99.02 % |
| Bus | Stood | 26 319 | 25 425 | 526 | 368 | 98.60 % |
| Bus | Passed | 12 314 | 189 | 12 015 | 110 | 99.11 % |
| Tram | Stood | 3 341 | 3 219 | 41 | 81 | 97.58 % |
| Tram | Passed | 117 | 32 | 83 | 2 | 98.29 % |
| Train | Stood | 1 335 | 387 | 661 | 287 | 78.50 % |
| Train | Passed | 11 | 0 | 1 | 10 | 9.09 % |

- Across both classes, 42 579 of 43 437 HSL calls are paired (**98.02 %**). Of the paired calls, 41 130 keep HSL's
  stood/passed class (**96.60 %**); 1 449 change class.
- The suspected confusion is real but concentrated in trains: 661 of the 1 228 stopped calls classified as passed are
  trains. Buses change 526 of 25 951 paired stopped calls (2.03 %), trams 41 of 3 260 (1.26 %), while trains change 661
  of 1 048 (63.07 %). HSL supplies almost no train passes, so their pass recall is not measurable from this hour.
- Train positions were already measured 10 % off route because station tracks are 50–58 m from the published shape;
  long platforms also defeated the small fixture. A larger global stop zone would tune the bus and tram majority to a
  train-specific map offset, so the detector stays unchanged. Per-mode route/stop tolerances need a separate design.
- Of our calls, 584 of 29 871 stopped calls (1.96 %) and 1 117 of 14 447 passed calls (7.73 %) remain unpaired after
  cross-kind matching: **1 701 of 44 318 (3.84 %)** overall. The other 1 226 event-level extra passes are HSL stopped
  calls classified differently, not independent phantom calls.
- The first regression bounds, accepted on 2026-11-17, are: at least 97 % of reference calls paired, at least 95 % of
  paired calls keeping their class, at most 5 % of detected calls unpaired, and event-time absolute p95 at most 10 s.
  This hour passes all four. Train quality is a known limitation of the shared stop zone.

### Stop events on the map

Stage 2 acceptance also asks for a **manual check of 20 random events on a map track**. On 2026-11-22 the Domain
track fixtures (same weekday peak hour 2026-11-04 06Z as above) were sampled with seed `20261122` via
`tools/map-spot-check/build_spot_check.py`: one stratified draw across `bus`, `tram`, `loop`, `detour`, `terminal` and
`train`, then filled to 20 from the remaining `ars` / `dep` / `pas` HSL reference events. Each panel plots the GTFS
shape, a ±45 s GPS window, the stop and the nearest vehicle fix at the event time in one MapLibre map with an event
list (OpenFreeMap tiles; a 20-panel grid hits the browser WebGL context limit).

| Check | Result |
|---|---|
| Arrivals (`ars`) in the sample (6) | Vehicle within 1–18 m of the stop; markers sit on the stop / platform |
| Departures / passes on bus, tram, loop, detour, terminal (13) | Vehicle on the same street or track past the stop (35–99 m); expected once the vehicle has left HSL's stop zone |
| Train departure in the sample (1) | 402 m from the stop at `dep` (163 m already at `ars`) — same long-platform / off-shape train limit recorded above; not a phantom call |

**Verdict:** 19 of 20 events look geographically correct on the track; the train outlier matches the known 2.7
limitation rather than a detector bug. Re-run: `python tools/map-spot-check/build_spot_check.py`.

## Schedule delay against HSL

Task 2.8 recomputes delay at each detected arrival as `actual arrival − scheduled arrival`, positive when late. The
scored hour, schedule and position pipeline are the same as "Stop detection against HSL" above. The HSL comparison value
is the normalized `dl` of the position whose timestamp became the detected arrival; a missing source value stays missing.
GTFS times are measured from local noon minus 12 hours of the service day, including values above 24:00 and daylight-saving
transition days.

| Actual arrivals | Compared with `dl` | No source `dl` | No scheduled arrival | Median calculated − `dl` | Absolute p95 | Within 30 s | Within 60 s |
|---:|---:|---:|---:|---:|---:|---:|---:|
| 28 473 | 27 997 (98.33 %) | 476 (1.67 %) | 0 | +1.00 s | 8.00 s | 98.16 % | 98.77 % |

- Every detected arrival had a scheduled time; comparison coverage is limited only by positions where HSL omitted `dl`.
- The +1 s median means the independently detected schedule deviation is one second later than HSL's value at the median.
  The absolute p95 of 8 s is close to the detector's event-time p95 and small enough for the map and the later ML baseline.
- `positions.enriched.delaySec` uses the source delay when present. Otherwise it keeps the most recent independently
  calculated arrival delay for that trip; the original source value remains inside the nested position for audit and ML.

## Bunching threshold

Task 2.9 orders fresh, on-route vehicles of one feed, GTFS route, direction and shared stop pattern by their distance
along the shape. The actual spatial gap is converted to seconds by interpolating the follower's GTFS stop times. Its
scheduled headway is the difference between the two trips' passage times at the follower's position. Pairs outside the
timed part of the pattern or in the opposite scheduled order are not scored.

The measurement replayed the complete Helsinki weekday **2026-11-04 00:00–24:00 local time** (03.11 22:00–04.11
22:00 UTC), with ten minutes of warm-up around four non-overlapping six-hour scoring windows. It used HSL snapshot 4
(2026-10-31 14:33), the normalizer, plausibility filter, trip lookup and route matching. A raw threshold crossing ends as
soon as the condition breaks; the production detector additionally keeps an active episode through interruptions shorter
than its 30 s recovery interval.

| Actual / scheduled headway | Raw crossings | Lasting ≥ 10 s | Lasting ≥ 30 s | Lasting ≥ 60 s | Bus ≥ 30 s |
|---:|---:|---:|---:|---:|---:|
| 10 % | 11 659 | 2 634 | 2 005 | 1 278 | 983 |
| 15 % | 13 857 | 3 110 | 2 419 | 1 646 | 1 239 |
| 20 % | 15 277 | 3 478 | 2 712 | 1 935 | 1 441 |
| **25 %** | **17 586** | **4 077** | **3 130** | **2 276** | **1 712** |
| 30 % | 19 885 | 4 849 | 3 716 | 2 703 | 2 121 |
| 40 % | 25 865 | 7 005 | 5 394 | 3 933 | 3 247 |
| 50 % | 34 501 | 10 093 | 7 904 | 5 943 | 5 094 |

The accepted rule is actual headway below **25 %** of scheduled headway for **30 continuous seconds**, with another
30 seconds outside the condition before the episode closes. The production state machine emitted **2 335 episodes**:
1 293 bus, 482 tram, 394 train and 166 metro. The recovery interval joined 795 brief breaks that the raw ≥ 30 s count
treated as separate episodes. By local time: 28 events at 00–06, 893 at 06–12, 1 108 at 12–18 and 306 at 18–24.

A second replay of the established 04.11 06:00–07:00 UTC hour ran the exact in-process path through normalized JSON,
`PartitionState`, stop and delay detection, enriched/stop/anomaly serialization, the per-partition event-time buffer and
`BunchingDetector`. It processed 5 579 194 raw records in 140.2 s: **39 800 raw records/s**, 3.32 times the 12 000/s replay
target, and emitted the same 202 episodes as the ordered baseline. This excludes Kafka network and broker waits; task
2.11 still measures the complete live service and lag.

## Warm thinned positions (stage 3.2)

Volume of the Timescale warm layer after thinning to one point / 10 s per vehicle (ADR-0015).

**Data / source:** Brief-derived estimate from the HSL Parquet measurement in `PROJECT_BRIEF` section 5.1 (evening rate), not a
new live disk sample. Live Aspire confirmation (>= 10 min Helsinki -> rows in `vehicle_positions` and Redis GEO) is a
manual acceptance check for issue #80.

**How (estimate):** full stream ~1.4 GB/day Parquet+zstd at the measured evening tempo; thinning to 1/10 s is about
one tenth of the points -> **~0.14 GB/day** warm series before Timescale compression. Row count order of magnitude:
~1 000 vehicles x 6 points/min x 1 440 min ~ **8-9 M rows/day** if the fleet stayed online all day (real fleet duty
cycles are lower).

| Layer | Figure | Kind |
|---|---|---|
| Cold Parquet (full HSL) | ~1.4 GB/day | Measured (brief section 5.1) |
| Warm Timescale (1/10 s) | ~0.14 GB/day | Brief-derived estimate |
| Hot Redis GEO | one member + hash / active vehicle; hash TTL 120 s | Design (ADR-0015) |

## Source to map latency (stage 3.8, local Aspire)

End-to-end delay for goal C3: wall clock when a live map vehicle update arrives in the browser minus
`VehiclePosition.ObservedAt` (source measurement time carried through Ingestor, Kafka, Processor, Worker, Redis and
SignalR).

**How:** open the Aspire `web` URL with `?bench=1`. The client records a sample only when SignalR delivers an
`updated` vehicle whose `observedAt` changed (Subscribe snapshots and repeats of the same observation are ignored).
Percentiles use linear interpolation on the sorted sample buffer (capacity 2 000). Negative delays (client clock behind
the source) and delays above 120 s are dropped.

### Baseline (before ADR-0018)

**Stack:** Aspire AppHost + Vite `web/`, live HSL, 2026-11-26 about 18:45–18:47 UTC. Processor cold-started with
`Kafka:AutoOffsetReset=Latest`. Steady state after Redis attrs were non-zero (~100 vehicles). Worker still used a single
10 s thinner and flushed on the 5 s Kafka commit interval; SignalR tick ~1 Hz.

| Metric | Value |
|---|---:|
| Samples (n) | 1 141 |
| p50 | **7.3 s** |
| p95 | **10.1 s** |
| Vehicles in viewport (steady) | ~100 |

### After ADR-0018 (hot Redis 250 ms + flush/tick 250 ms)

**Stack:** same machine, live HSL, 2026-11-26 about 19:32–19:34 UTC. AppHost Ingestor `full`, Processor/Worker
dedicated Aspire consumer groups with `AutoOffsetReset=Latest`, `PositionSink:HotThinningInterval` /
`FlushInterval` 250 ms, `MapDeltaTicker` 250 ms. Steady state ~165 vehicles in the Helsinki viewport; buffer filled to
capacity within ~90 s.

| Metric | Value |
|---|---:|
| Samples (n) | 2 000 |
| p50 | **3.06 s** |
| p95 | **3.75 s** |
| Vehicles in viewport (steady) | ~165 |

(Intermediate check with hot thin 1 s earlier the same evening: p50 3.42 s / p95 4.64 s, n=2 000.)

**Vs goal C3 (p95 < 2 s):** this 2026-11-26 window was above 2 s. Later synchronized windows met the goal. Honest floor from source age alone (HSL `vp` `tsi`, archive hour
2026-11-04) is already p50 0.55 s / p95 1.16 s — see "Source delay" above; `tsi` is whole seconds so the floor reads up
to 1 s high. After ADR-0018 the path dropped ~6 s at p95 vs the baseline, but ~2 s of our path remain above the
budget.

### Segment ages (after ADR-0018)

Same stack and method, 2026-11-26 about 19:55–19:57 UTC, steady state (~90 vehicles). Worker writes
`redis_written_at` on each Redis hash; API stamps `sentAt` on each SignalR delta. `?bench=1` records four delays on
the same samples (only when stamps are present):

| Segment | Formula | p50 | p95 | n |
|---|---|---:|---:|---:|
| **total** | browser − `observedAt` | **3.00 s** | **3.73 s** | 2 000 |
| **to Redis** | `redisWrittenAt` − `observedAt` | **2.73 s** | **3.41 s** | 2 000 |
| **Redis → send** | `sentAt` − `redisWrittenAt` | **285 ms** | **513 ms** | 2 000 |
| **send → browser** | browser − `sentAt` | **2 ms** | **9 ms** | 2 000 |

**Reading:** almost all of the remaining C3 gap sits **before Redis** (source age + Ingestor + Kafka + Processor +
Worker hot thin/flush). The 250 ms map tick is a few hundred milliseconds at p95; SignalR and the browser are
negligible. Next cut should refine “to Redis” with existing `lag_time` metrics / ingest receive time — not further
tick shrinkage. Push-on-write SignalR stays deferred (ADR-0018).

### Ingest receive stamp (source age vs pipeline)

**Instrumentation (2026-11-27):** `VehiclePosition.IngestedAt` carries `RawRecord.ReceivedAt` from `PositionRouter`
through Kafka JSON → Redis hash `ingested_at` → SignalR `ingestedAt`. `?bench=1` splits **to Redis** into:

| Segment | Formula |
|---|---|
| **source age** | `ingestedAt` − `observedAt` |
| **ingest → Redis** | `redisWrittenAt` − `ingestedAt` |

Kafka `CreateTime` / `lag_time` semantics are unchanged (produce enqueue, not ingest receive). Live numbers for the
new segments are in the pipeline-cuts table below; correlate `ingest→Redis` with
`transitpulse.processor.lag_time` and `transitpulse.worker.positions_lag_time` when available.

### Pipeline cuts toward C3 (2026-11-27)

Code changes after ADR-0018: Redis flush **before** Timescale; `FlushInterval` **100 ms**; Kafka
`LingerMs` **0**; pipelined Redis `HashGetAll`; map tick **100 ms**.

**Live remasure:** Aspire AppHost + Vite `web/?bench=1`, live HSL, 2026-11-27 about 19:28–19:31 UTC. Processor/Worker
consumer groups reset to empty so `AutoOffsetReset=Latest` took the tip (otherwise a multi-hour backlog aged the map).
Steady ~100+ vehicles; buffer filled to capacity.

| Segment | p50 | p95 | n |
|---|---:|---:|---:|
| **total** | **402 ms** | **1.22 s** | 2 000 |
| **to Redis** | 320 ms | 1.15 s | 2 000 |
| **source age** | 142 ms | 281 ms | 2 000 |
| **ingest → Redis** | 134 ms | 1.00 s | 2 000 |
| **Redis → send** | 70 ms | 126 ms | 2 000 |
| **send → browser** | 3 ms | 13 ms | 2 000 |

**Vs goal C3 (p95 &lt; 2 s):** **met** on this window (1.22 s). Prior post–ADR-0018 total p95 was ~3.7 s.

## Stage 4.2 — stop events vs GTFS timetable (Bergen / Boston)

Neither Entur nor MBTA publishes an HSL-style stop-event ground truth. The contract check for task 4.2 therefore
compares our detected `arrival` / `departure` rows in `stop_events` to the **active GTFS** `stop_times` of the same
`trip_id` + `stop_sequence`, using `ScheduleDeviation` (local service day, noon−12 h, feed TZ). `passed` is not scored
(no scheduled instant). `stop_events.delay_sec` is still null from the sink (known STATUS item); the deviation here is
computed only for this measurement.

**Window:** live Aspire, events with `at` in the last **3 h** before 2026-11-29 ~20:25 UTC. Active snapshots:
`entur-sky` 5, `mbta` 6. Join coverage on arr/dep: **100 %** (every event had a matching `stop_times` row).

| Feed | Kind | n | Median signed | Absolute p95 | Within 2 min | Within 5 min |
|---|---|---:|---:|---:|---:|---:|
| entur-sky | arrival | 16 | −26 s | 201 s | 56 % | **100 %** |
| entur-sky | departure | 23 | +47 s | 228 s | 78 % | 96 % |
| mbta | arrival | 1 666 | +154 s | 680 s | 36 % | 70 % |
| mbta | departure | 1 736 | +181 s | 749 s | 35 % | 67 % |

- **Bergen:** small live sample (evening); every arrival within 5 min of the timetable; median near on-time.
- **Boston:** much denser sample; median ~2.5–3 min late vs schedule is consistent with urban bus/rail running late,
  not with a broken trip_id or stop_sequence path (100 % join). Absolute p95 of 10–12 min includes truly late trips.
- This is **not** the HSL 2.7 stop-feed match (class + ≤10 s p95). MBTA TripUpdates still carry no `delay` field
  (stage 1); ET/TU absolute times are predictions, not observed stop calls, so the timetable is the shared official
  baseline for both cities until a stop-call archive exists.

## Stage 8 Ingestor replay baseline

Measured on 2026-12-11 at `4a694d5` with a Windows .NET 10 Release build and
local Redpanda `v26.2.4`, configured with one shard and a 1 GiB memory target.
The input is the full HSL feed from 2026-11-04 06:00 to 06:05 UTC, end
exclusive, from `hsl-20261104T06Z-0.parquet` (SHA-256
`1e695c4c2b8c08c9a45ec9fb2c8e2a2f02cb45fb66df82a1c8d779c59e2eef78`).
Each run used a fresh Kafka topic with 12 partitions.

| Replay speed | Raw records | Replay source time | Raw records/s | Positions in Kafka | Process wall time | Kafka positions/s over process lifetime |
|---|---:|---:|---:|---:|---:|---:|
| ×10 | 470,504 | 30.01 s | 15,679 | 365,163 | 32.54 s | 11,220 |
| ×50 | 470,504 | 14.57 s | 32,300 | 365,163 | 16.17 s | 22,577 |

Kafka counts come from the sum of partition high watermarks minus starting
offsets after shutdown. Both counts matched the Ingestor summary. The raw
rate uses the replay source timer. The Kafka rate uses total process wall
time, including startup and shutdown. A five-minute window takes about
6 seconds at ideal ×50 pacing. The measured source took 14.57 seconds.
The ×10 wall-time Kafka rate was below 12,000 positions/s. The connected
pipeline rates and lag are recorded in the later stage 8 sections.

### Reproduce the baseline

Run from the repository root with local Docker running. Use the full HSL
archive root for the rates above. The
[committed tram 9 fixture](../tests/TransitPulse.Replay.Tests/Fixtures/hsl-tram-9-hour/README.md)
can use the same commands and timestamps with its own `archive` subdirectory.
It produces 3,134 Kafka positions from 12,534 raw records at both speeds.

```powershell
dotnet build src/TransitPulse.Ingestor/TransitPulse.Ingestor.csproj -c Release
$archive = Read-Host 'Path to archive root'
$broker = 'transitpulse-stage8-baseline'
docker run --rm --detach --name $broker --publish 127.0.0.1:29092:29092 --memory 1536m `
  redpandadata/redpanda:v26.2.4 redpanda start --smp 1 --memory 1G --overprovisioned `
  --kafka-addr internal://0.0.0.0:9092,external://0.0.0.0:29092 `
  --advertise-kafka-addr internal://127.0.0.1:9092,external://127.0.0.1:29092
docker exec $broker rpk cluster health
```

Once `rpk cluster health` reports `Healthy: true`, run both speeds.

```powershell
$dll = 'src/TransitPulse.Ingestor/bin/Release/net10.0/TransitPulse.Ingestor.dll'
$runId = [guid]::NewGuid().ToString('N').Substring(0, 8)
try {
    foreach ($speed in 10, 50) {
        $topic = "positions.raw.stage8-$runId-x$speed"
        $timer = [Diagnostics.Stopwatch]::StartNew()
        dotnet $dll '--Ingestor:Mode=replay' "--Archive:RootDirectory=$archive" `
          '--Replay:From=2026-11-04T06:00:00Z' '--Replay:To=2026-11-04T06:05:00Z' `
          '--Replay:Feeds:0=hsl' "--Replay:Speed=$speed" '--Kafka:BootstrapServers=127.0.0.1:29092' `
          "--Kafka:PositionsTopic=$topic" '--OTEL_EXPORTER_OTLP_ENDPOINT='
        $timer.Stop()
        if ($LASTEXITCODE -ne 0) { throw "Replay at x$speed failed." }

        $offsets = docker exec $broker rpk topic describe $topic -p --format json
        if ($LASTEXITCODE -ne 0) { throw "Could not read Kafka offsets for $topic." }
        $partitions = ($offsets | Out-String | ConvertFrom-Json).partitions
        $positions = ($partitions | ForEach-Object {
            $_.high_watermark - $_.log_start_offset
        } | Measure-Object -Sum).Sum
        "Speed $speed, $positions positions, $($timer.Elapsed.TotalSeconds) process seconds"
    }
}
finally {
    docker stop $broker
}
```

## Stage 8 connected pipeline replay

The connected runs use the same five-minute HSL input and the same Release
code as the Ingestor baseline. Ingestor, Processor, Worker and API ran as
Windows host processes. Redpanda, TimescaleDB and Redis ran in local Docker
with the demo's resource limits. The matching HSL snapshot
`2026-11-03T1433Z.zip` supplied 10,435,320 stop times. The import and
Processor schedule load finished before the timed runs.

Each speed used its own Kafka topics, consumer groups and copy of the
imported database. Redis was empty at the start of each run. Compression
and retention jobs on the historical position and event tables were paused
in the benchmark databases so cleanup could not race the run. The Worker
used its usual 250 ms hot thinning, 10 s warm thinning, 100 ms flush interval
and five-second offset commits. Telegram and model inference were disabled.
A single SignalR client subscribed to a Helsinki viewport. The run did not
replay browser traffic or measure live source-to-map latency.

| Measure | ×10 | ×50 |
|---|---:|---:|
| Replay source, raw records/s | 15,682 | 28,064 |
| Kafka input in the central replay interval, positions/s | 13,068 | 24,494 |
| Processor output in the same interval, positions/s | 13,422 | 13,753 |
| Peak sampled Processor lag, positions | 116,608 | 224,158 |
| Peak sampled Worker position lag | 318,593 | 329,692 |
| Elapsed to all four groups caught up | 104.9 s | 105.7 s |
| Time from Ingestor exit to all four groups caught up | 72.8 s | 86.1 s |
| SignalR frames with added or updated vehicles | 287 | 310 |

Both runs consumed 365,163 input positions and produced 365,160 enriched
positions. The dead-letter topic remained empty. The Worker persisted
36,364 warm positions, 5,922 stop events and 22 anomaly events in each run.
All four consumer groups reached zero lag, and `/health` returned Healthy.

The central interval runs from the first to the last sample with between 5%
and 95% of the final Kafka input. Lag is the log-end offset minus the
committed offset and includes work awaiting the next commit. The ×10
central Kafka input exceeded the C2 position-rate target, but Worker lag
grew during replay. Speeding up ingestion at ×50 raised peak lag with
little change to total time to drain. The connected run has yet to meet C2.

| Component | ×10 peak CPU / memory | ×50 peak CPU / memory |
|---|---:|---:|
| Ingestor | 203% / 269 MiB | 194% / 266 MiB |
| Processor | 147% / 244 MiB | 144% / 330 MiB |
| Worker | 81% / 330 MiB | 76% / 325 MiB |
| API | 72% / 127 MiB | 73% / 126 MiB |
| Redpanda | 92% / 428 MiB | 78% / 531 MiB |
| TimescaleDB | 74% / 594 MiB | 65% / 590 MiB |
| Redis | 61% / 25 MiB | 60% / 31 MiB |

CPU is a percentage of one core. Application memory is peak working set and
container memory is Docker's sampled usage. Peaks occur at different times.

![Kafka rates, committed-offset lag and local resource usage at ×10 and ×50](images/stage8-connected-replay.png)

### Sampling and reproduction

1. Use the archive range and Release Ingestor settings from the previous
   [baseline](#stage-8-ingestor-replay-baseline). Use the database, Redis,
   Kafka and Worker settings from the [demo stack](demo-compose.md) for
   an isolated local run. Import the matching HSL snapshot and set the
   Processor's `Schedule:ServiceDate` to `2026-11-04`.
2. Before starting Ingestor, wait for the Processor's schedule load log,
   four stable Kafka groups and the API's `/health`. Subscribe to the
   `/hubs/vehicles` hub with a Helsinki viewport. The measured viewport
   was west 24.7, south 60.05, east 25.18 and north 60.45.
3. During and after replay, sample `rpk group describe --format json` for
   the Processor and the Worker's position, stop and anomaly groups.
   Record log-end offsets and committed offsets. Continue until the
   Ingestor exits and all four groups reach zero lag. Sample application
   working sets and CPU time and use `docker stats --no-stream` for the
   three infrastructure containers.
4. Verify the final Kafka offsets, the dead-letter topic, row counts in
   TimescaleDB, and at least one SignalR frame with vehicle data.

### Worker position sink profile

The profile repeats the connected ×10 run with the stop and anomaly sinks
active. Configure OTLP for the Worker and collect
`transitpulse.worker.positions_operation_duration` and
`transitpulse.worker.positions_flush_batch_size` from its meter.
The benchmark sends cumulative histograms to a local OTLP receiver and
reads the final export after all four consumer groups have caught up.

The duration metric covers successful calls. Redis and Timescale record
the wall time of their respective store calls. The Kafka measurement
includes collecting the latest offset per partition and committing it.
Batch size counts positions passed to each store. The timings exclude
polling, parsing, thinning and retry delays.

| Successful operation | Calls | Total wall time | Mean duration | p95 bucket upper bound | Mean / max positions per flush |
|---|---:|---:|---:|---:|---:|
| Redis flush | 158 | 28.97 s | 183 ms | 1,000 ms | 2,306 / 8,763 |
| Timescale flush | 89 | 68.36 s | 768 ms | 2,000 ms | 409 / 1,201 |
| Kafka offset commit | 19 | 0.22 s | 12 ms | 50 ms | — |

Timescale accounted for 70% of the combined time in those three operations.
The benchmark took 112.4 seconds to drain all four Kafka groups. It
persisted the same 36,364 warm positions, 5,922 stop events and 22 anomaly
events as the earlier connected run. The exported Timescale batch sizes
sum to the persisted position count, and the dead-letter topic was empty.

The profiled `VehiclePositionStore.InsertManyAsync` awaits one INSERT per
position inside a transaction.

### Batched Timescale position writes

The experiment repeated the same ×10 profile with `NpgsqlBatch` groups of
up to 512 ordered INSERT commands. One transaction covered the entire
flush. Each INSERT used the existing primary key and conflict clause.
For the control, the instrumented Worker used the original position store.
Both runs used fresh Kafka groups and topics, an empty Redis and separate
copies of the same imported schedule. [Npgsql batching](https://www.npgsql.org/doc/basic-usage.html#batching)

| Measure | Per-row control | Batched writes |
|---|---:|---:|
| Total time in Timescale position flushes | 64.64 s | 21.99 s |
| Total time in Redis position flushes | 26.92 s | 44.56 s |
| Peak sampled Worker position lag | 325,386 | 308,148 |
| Position group caught up | 101.9 s | 86.6 s |
| Stop-event group caught up | 87.9 s | 123.9 s |
| All four groups caught up | 101.9 s | 123.9 s |

Elapsed times start with the Ingestor. Each run persisted 36,364 warm
positions and 5,922 stop events, and the dead-letter topic remained empty.
The Processor published 22 anomaly events in the control and 21 in the
experiment, with 14 IDs shared. All emitted anomalies were stored. The
difference was already present in the Processor's Kafka output.

Batching reduced time in the position store by 66%. The stop-event group
was last to catch up in the batched run, and the total drain took 22 s
longer than in the control. These are individual local runs. The batch
variant remains an experiment. The [stop-event profile](#stop-event-write-profile)
below repeats the comparison.

### Stop-event write profile

The connected ×10 replay profiles the same `StopEventStore` against two
position write strategies. The Worker exports
`transitpulse.stop_events.write_duration` with an `operation` dimension
for connection open, transaction begin, advisory lock, DELETE, INSERT,
commit and the complete upsert. The durations include client-to-database
round trips. The upsert total includes its individual operations and ends
at commit. It excludes later Kafka commits and connection disposal.

Each run uses its own copy of the imported GTFS database, fresh Kafka
topics and groups, and an empty Redis. Samples of active PostgreSQL
backends supplement the client timings. The advisory-lock query is also
used by other sinks. These samples cover waits present at sampling time.

| Measure | Per-row positions | Batched positions |
|---|---:|---:|
| Open connection | 0.046 s | 0.055 s |
| Begin transaction | 0.020 s | 0.022 s |
| Advisory lock call | 12.85 s | 13.96 s |
| DELETE | 15.41 s | 16.90 s |
| INSERT | 13.04 s | 14.65 s |
| PostgreSQL commit | 41.70 s | 42.67 s |
| Complete stop upserts | 83.44 s | 88.67 s |
| Mean time per stop upsert | 14.09 ms | 14.97 ms |
| Timescale position flushes | 67.92 s | 15.56 s |
| Position group caught up | 107.87 s | 64.48 s |
| Stop-event group caught up | 94.83 s | 97.45 s |
| All four groups caught up | 107.87 s | 97.45 s |

Use the final cumulative OTLP sums for operation totals and measure group
times from Ingestor launch. The sinks run concurrently. Both runs processed
365,163 input positions and persisted 36,364 warm positions, 5,922 stop
events and 22 anomalies. Each stop operation had 5,922 measurements.
The API passed health checks and streamed map updates in both runs. Both
dead-letter topics stayed empty.

Commit accounted for 50% and 48% of stop upsert time. In the batched run,
the first two-second export showing all 36,364 Timescale positions also
showed 2,913 completed stop upserts averaging 19.39 ms. The remaining
3,009 averaged 10.70 ms. Other services also finished work during the
replay, so this split cannot isolate database contention. Across 30 and
28 snapshots of active PostgreSQL clients, no advisory lock wait appeared.
Short waits could fall between samples.

The batched run finished 10.42 s earlier here and 22 s later in the
previous comparison. Position writes sped up both times, but the effect
on the full pipeline remains uncertain. Repeat alternating runs before
adopting the change. A separate experiment can spread commit cost over
small groups of stop events while preserving per-ID serialization and
advancing Kafka offsets only after the transaction succeeds.

### Repeated position and stop write experiments

The next six connected ×10 replays used the same five-minute HSL input,
fresh groups and topics, an empty Redis and a separate schedule copy per
run. A used single position INSERTs. B used the 512-command position
batches described above. G kept B's position writes and grouped up to
16 stop events in one transaction. The table follows execution order.

| Run | Positions caught up | Stops caught up | All groups caught up | Stop transactions | Stop commit time |
|---|---:|---:|---:|---:|---:|
| A1 | 105.32 s | 90.37 s | 105.32 s | 5,922 | 41.88 s |
| B1 | 61.52 s | 94.73 s | 94.73 s | 5,922 | 41.58 s |
| A2 | 101.33 s | 87.64 s | 101.33 s | 5,922 | 39.30 s |
| B2 | 60.90 s | 93.79 s | 93.79 s | 5,922 | 41.34 s |
| G1 | 58.02 s | 71.81 s | 71.81 s | 1,938 | 16.08 s |
| G2 | 62.19 s | 70.57 s | 70.57 s | 1,808 | 15.02 s |

Elapsed times start at Ingestor launch. Stop commit time sums successful
PostgreSQL commits. Mean time to zero lag fell from 103.32 s in A to
94.26 s in B and 71.19 s in G. The combined change saved 31% against A
and 24% against B in this series. Two runs per configuration and a fixed
order limit the comparison. The earlier batch regression remains relevant.

In G the Worker polls without waiting after the first message. It stops
at the batch limit, an empty poll or partition EOF. Each event still has
its own lock, DELETE and INSERT. Stable ordering by ID preserves the last
delivery for repeated IDs. The sink makes offsets eligible for commit
after database success. Integration tests cover rollback, concurrent
writers, replay after a database failure and an unreadable record.

All six runs processed 365,163 input positions. Checksums of the ordered
rows excluding `written_at` matched across runs for 36,364 warm positions
and 5,922 stop events with distinct IDs. The Processor emitted 22 anomalies
in the first five runs and 21 in the last. Each stored count matched its
topic end offset. All dead-letter topics stayed empty and the API passed
health and SignalR checks.

Even with both changes, peak sampled position lag reached 260,372 and
250,077. The pipeline took another 39.91 s and 38.67 s after Ingestor
exit to catch up.

### Browser delay during paced replay

The [connected pipeline](#stage-8-connected-pipeline-replay) ran the same
five-minute HSL archive at ×10. One Chrome 158 headless tab replaced the
synthetic subscriber. The production web build used the default Helsinki
camera, a 1280 × 800 viewport and a local background style without external
tiles. The final subscription covered 24.89318–24.98882 E and
60.15613–60.18586 N. Each run used a fresh browser profile, Redis,
database copy, topics and consumer groups.

The baseline used individual position INSERTs and one transaction per stop.
The optimized Worker used position batches and grouped stop transactions from
the [write comparison](#repeated-position-and-stop-write-experiments).
Rows are in execution order.

| Worker | Updates | Total p50 | Total p95 | Scheduled release to Redis p95 | Redis to browser p95 | API send to browser p95 |
|---|---:|---:|---:|---:|---:|---:|
| Baseline 1 | 12,500 | 31.23 s | 68.57 s | 68.17 s | 499 ms | 11 ms |
| Both changes 1 | 12,864 | 25.50 s | 37.28 s | 36.96 s | 637 ms | 5 ms |
| Both changes 2 | 15,919 | 20.31 s | 32.89 s | 32.59 s | 519 ms | 8 ms |
| Baseline 2 | 14,949 | 27.94 s | 67.01 s | 66.70 s | 521 ms | 7 ms |

![Map update p95 by two-second interval of scheduled replay time](images/stage8-map-delay.png)

Use the [browser capture instructions](../web/README.md#measuring-scheduled-replay-to-browser)
with the Ingestor and browser on the same host. The scheduled release is
`start + (ingestedAt - first) / speed`, using the first archived receive
time and UTC start from the replay clock log. This includes delays if the
Ingestor falls behind schedule. The endpoint is the accepted SignalR update
before rendering. Redis time marks the start of the Worker write. The
send-to-browser interval is part of Redis-to-browser time. Each percentile
is computed independently.

The capture covers the full run through one second after all groups caught
up. It counts changed observations in accepted updates, omitting snapshots
and repeats. The map can combine many upstream positions into one update.
Sample counts therefore vary even with the same 365,163 input positions.
The city comparison made four requests per run that returned HTTP 404 for
Boston and Bergen punctuality on the Helsinki-only database. The Helsinki
map remained connected and the dead-letter topics stayed empty.

Both optimized runs reduced the delay before the Worker started writing to
Redis. The backlog still grew during replay. The live C3 target uses
source observation time and needs a separate live measurement.

### Position history and repeated Redis writes

These six [browser replays](#browser-delay-during-paced-replay) kept the
position batches and grouped stop transactions from the previous experiment.
The control ran first and fourth. Runs two and three skipped only the
Timescale position write in an isolated diagnostic build. Runs five and six
kept history and sent the last accepted position per (feed, vehicle) within
each Redis flush. All runs used the same thinning and flush intervals.

| Run | Positions sent to Redis | Redis time | Position SQL time | Position group caught up | Browser updates | Browser p95 |
|---|---:|---:|---:|---:|---:|---:|
| Control 1 | 364,279 | 35.55 s | 18.61 s | 71.16 s | 15,867 | 37.07 s |
| No history 1 | 364,279 | 40.84 s | — | 58.89 s | 16,263 | 24.25 s |
| No history 2 | 364,279 | 39.15 s | — | 58.65 s | 19,774 | 21.76 s |
| Control 2 | 364,279 | 34.43 s | 17.09 s | 69.13 s | 15,622 | 31.05 s |
| Latest per vehicle 1 | 70,359 | 12.28 s | 19.01 s | 46.42 s | 10,676 | 20.59 s |
| Latest per vehicle 2 | 80,544 | 12.53 s | 18.42 s | 46.44 s | 12,198 | 19.44 s |

![Position write time and browser p95 for the three configurations](images/stage8-position-history.png)

The Worker writes Redis first, then waits for Timescale before consuming
more messages. A slower history write delays the next map update. Skipping
history reduced delay in both comparisons but left over 21 s of browser
p95 and discarded all 36,364 history rows. The bypass exists only in the
benchmark setup.

The first four runs sent three Redis commands per accepted position,
updating the GEO index, attribute hash and expiry. Counting distinct
feed and vehicle pairs within each flush showed that 77–82% of positions
repeated a key. Client timers in the control measured 6.44–7.14 s building
commands, 5.71–6.30 s in `Execute` and 21.95–22.10 s awaiting completion
after dispatch. These last timings include network and client scheduling.
The next deadline is set from the start of the previous flush. A long
write can therefore trigger a flush after just one more message. In the
control, 110 of 221 and 107 of 213 Redis flushes held one position.

The latest-per-vehicle buffer keeps the full accepted update, including
the ETA snapshot, until the Redis write succeeds. It preserves the
independent history buffer and the existing Kafka commit order.
The browser received fewer intermediate updates. With two runs per
configuration and differing sets of visible updates, these percentiles
describe the observed map experience in this replay only.

Checksums matched for all 36,364 history rows in the four runs that kept
history, and for all 5,922 stop events across the six runs, excluding
`written_at`. Final Redis GEO scores and attributes for 1,295 vehicles
matched control 2 in both latest-per-vehicle runs, excluding
`redis_written_at`. The dead-letter topics stayed empty. No history 2
received 21 anomalies and the other runs received 22, matching the
Processor output in each case.

The position group caught up at about 46 s with the new buffer. The
stop-event group finished last at 70.55 s and 71.04 s. The [full hour](#peak-hour-at-ten-times-speed)
shows how the backlog grows under sustained load.

### Map cadence at normal replay speed

The [browser setup](#browser-delay-during-paced-replay) replayed the same
five minutes of Helsinki traffic at ×1, once per variant. Both Workers
used batched position inserts and grouped stop transactions. The control
sent every accepted hot position to Redis. The second run kept only the
last accepted update per feed and vehicle in each flush.

| Metric | Control | Latest per vehicle |
|---|---:|---:|
| Positions sent to Redis | 364,279 | 354,100 |
| Accepted browser updates | 55,218 | 54,496 |
| Scheduled release to browser p95 | 999 ms | 883 ms |
| Rendered marker updates sampled | 39,835 | 39,325 |
| Scheduled release to render p50 | 194 ms | 184 ms |
| Scheduled release to render p95 | 1,008 ms | 903 ms |
| Marker update gap p95 | 1,916 ms | 1,900 ms |
| Movement intervals sampled | 21,830 | 21,857 |
| Movement gap p50 | 1,001 ms | 1,001 ms |
| Movement gap p95 | 3,017 ms | 3,016 ms |

![Render delay and marker movement gaps by replay minute](images/stage8-map-cadence.png)

The [marker probe](../web/README.md#measuring-marker-cadence) queries the
vehicle circles on MapLibre render events with the camera fixed. An update
requires a changed observation for a continuously visible vehicle. A
movement interval runs between two changes of its rendered point, so
stops and gaps in source data can lengthen it. First sightings and
repeated frames are excluded. The chart groups samples by the scheduled
release minute of the later observation. Render time precedes physical
display. Neither measure establishes live source-to-map latency.

At ×1 only 3.3% of the control's Redis positions repeated a key within
the same flush. Movement intervals were similar despite the smaller
number of rendered updates. The second run had lower p95 delay, but a
single pair cannot establish a consistent speedup.

Checksums matched for 36,364 history rows, 5,922 stop events and the
final Redis state of 1,259 vehicles with unexpired attributes, excluding
write timestamps. All consumer groups caught up and both dead-letter
topics stayed empty. The Processor emitted one anomaly in the control
and two in the second run. Each reached storage. The comparison panel
again received four HTTP 404 responses per run for the two unloaded cities.

### Peak hour at ten times speed

Repeat the [browser setup](#browser-delay-during-paced-replay) with the
[connected pipeline sampling steps](#sampling-and-reproduction). Extend
the HSL window to 2026-11-04 06:00–07:00 UTC, set replay speed to 10 and
load the 2026-11-03T1433Z GTFS snapshot. This single run used the
[experimental Worker](https://github.com/starmucks/transit-pulse/tree/cbc11436cbbd7f19d6895b0832ed5cac5c83553e)
with [Redis flush logging](https://github.com/starmucks/transit-pulse/commit/e3957f1db77f7202c511bcce4f123efc449c2207), batched
position inserts, grouped stop transactions and the latest accepted
position per vehicle per Redis flush. Position history stayed enabled.

Build only the Worker from the diagnostic revision in a separate checkout.
Run its Release binary in place of the standard Worker. Keep the Ingestor,
Processor, API and web build at `1789b7f`. The full HSL archive and GTFS
snapshot are external inputs. The committed tram fixture has lower volume.

```powershell
git fetch origin experiment/stage-8-latest-positions
git worktree add --detach ../peak-worker e3957f1db77f7202c511bcce4f123efc449c2207
dotnet build ../peak-worker/src/TransitPulse.Worker -c Release
```

| Measure | Observed | C2 target |
|---|---:|---:|
| Input records over 360.005 s | 5,579,194 · 15,498/s | ≥ 15,000/s |
| Published positions over 360.005 s | 4,293,983 · 11,928/s | ≥ 12,000/s |
| Published positions over 362.30 s including startup and exit | 11,852/s | |
| Published positions in the central 5–95% interval | 11,956/s | |

The final raw topic offset matched the Ingestor count. After filtering,
this hour contains 26,017 fewer positions than the 4,320,000 needed to
average 12,000/s over exactly six minutes. The Worker also fell behind
at the observed rate.

![Kafka lag for the Processor and Worker during and after replay](images/stage8-peak-hour.png)

| Consumer | Peak sampled lag | Lag at Ingestor exit | Final offset reached (s from launch) |
|---|---:|---:|---:|
| Processor | 128,905 | 46,529 | 365.73 |
| Worker positions | 956,202 | 937,765 | 406.71 |
| Worker stop events | 49,931 | 49,931 | 714.50 |
| Worker anomalies | 9 | 0 | 362.30 |

All four groups reached zero lag 352.20 s after Ingestor exit. The
dead-letter topic was empty and API health passed. Storage contained
420,342 history rows and 200 anomalies. Two stop IDs appeared twice
among 71,606 Kafka messages. The set of 71,604 distinct IDs matched
the database exactly.

Scheduled release to browser p95 reached 85.62 s across 33,785 accepted
updates. This measures replay delay only. The comparison panel received
four HTTP 404 responses for the two unloaded cities. See the
[separate weekday peak check](#three-city-live-peak) for live traffic.



### Event-time partition pacing under ten times speed

On an uneven fetch the process-wide bunching watermark tracks the slowest
partition, so leaders grow a large pending set that every Redis checkpoint
must serialize. Pausing partitions whose latest `ObservedAt` leads the
slowest assigned partition by more than 20 s (resume below 10 s) bounds that
set. Disable with `Kafka:EventTimeSkewPause=00:00:00`.

Local evidence on the same HSL 2026-11-04 06:00–07:00 UTC hour at ×10, with
stop-batch Worker EOF notifications off:

| Run | Drain | Peak Processor Kafka lag | Peak Worker positions lag | Peak bunching pending | Peak checkpoint |
|---|---:|---:|---:|---:|---:|
| Unpaced (`fill15h`) | 479 s | 1,007,191 | 355,969 | — | — |
| Paced 20 s / 10 s (`p15pace`) | 538 s | 1,529,218 | 134,040 | 33,926 | 16.3 MB |

Isolated Processor-only pacing on the same raw topic cut peak pending about
7× (≈525k → ≈70k) and peak checkpoint about 7× (≈220 MB → ≈30 MB) for ≈5%
extra wall time. Full-pipeline Kafka Processor lag rises under pacing because
paused partitions hold an unconsumed backlog; treat pending count and
checkpoint bytes as the success metrics. Worker positions lag fell.

### Worker write path under ten times speed

Same HSL hour and ×10 pacing as above. After stop-event Kafka batches landed,
the Worker still trailed: ingest about 12.1k enriched positions/s versus about
8.8k commits/s, so positions lag peaked near 1.34M (`stop15h`). Three write-path
changes closed that gap: `INSERT … SELECT FROM unnest` for warm positions,
one `NpgsqlBatch` per stop-event group, and flush-deadline rearm after slow
writes.

| Run | Drain | Peak positions lag | Peak stop lag | Peak Processor lag | Positions commit / arrive (60–300 s) |
|---|---:|---:|---:|---:|---:|
| `stop15h` (Kafka stop batches only) | 735 s | 1,337,198 | 51,364 | 150,015 | 8,770 / 12,104 /s |
| `opt15h` (unnest + stop `NpgsqlBatch` + flush rearm) | 445 s | 157,388 | 26,278 | 108,522 | 11,845 / 11,988 /s |
| `p15pace` (experimental Worker; Processor starved) | 538 s | 134,040 | 1,535 | 1,529,218 | 7,605 / 7,578 /s |

![Kafka lag for Worker positions and stop events: stop15h vs opt15h](images/stage8-worker-opt15h.png)

`opt15h` keeps the Processor near the tip while the Worker matches arrival rate.
Peak positions lag is in the same band as `p15pace` without starving enriched
output.

## Map and API load

On 2026-12-13, k6 1.4.2 ran on the same Windows host as the four .NET 10
Release processes at `dc2aeee`. The [connected pipeline](#sampling-and-reproduction)
replayed the full five-minute [HSL input](#stage-8-ingestor-replay-baseline)
at ×1. The API had no ETA bundle or OTLP exporter. k6 connected directly
to Kestrel over loopback. No browser, reverse proxy or TLS was involved.

Run [the k6 script](../load/README.md) once per row in order. Start a
discarded 1-map, 1-reader warm-up 15 s after launching Ingestor. Leave
about three seconds between invocations. Each map holds the same central
Helsinki viewport for 30 s. Each reader rotates between route shapes,
stop events and incidents with a one-second pause. A separate observer
polled `/api/v1/map/activity` once per second to confirm the subscription
counts and check for map tick failures. Observer traffic is excluded.

| Maps / readers | Start (s) | GETs | GET/s | GET p50 / p95 / p99 (ms) | First update p95 (ms) | Updates/s per map | Gap p50 / p95 / p99 (ms) |
|---|---:|---:|---:|---:|---:|---:|---:|
| 1 / 1 | 49 | 30 | 0.98 | 14 / 43 / 62 | 105 | 6.05 | 106 / 482 / 1,031 |
| 10 / 3 | 83 | 90 | 2.94 | 13 / 47 / 51 | 222 | 6.09 | 110 / 321 / 1,004 |
| 30 / 10 | 118 | 300 | 9.74 | 10 / 59 / 82 | 273 | 2.72 | 250 / 962 / 3,377 |
| 60 / 20 | 152 | 600 | 19.49 | 11 / 49 / 64 | 663 | 1.70 | 516 / 1,187 / 1,486 |
| 1 / 1 | 186 | 30 | 0.98 | 10 / 43 / 49 | 45 | 7.23 | 103 / 230 / 977 |

![Update frequency per map and p95 gaps by k6 step](images/stage8-k6.png)

All 102 sessions stayed open and received at least one matching delta.
The five steps delivered 7,930 nonempty updates. All 1,050 HTTP reads
returned JSON arrays with status 200. No failed map ticks were observed.
The replay published 365,163 positions. All four consumer groups reached
zero committed lag 4.05 s after Ingestor exit. The dead-letter topic was
empty. With the API stopped, a separate negative control exited with k6
code 99 on the checks and HTTP failure thresholds.
Rates use k6 elapsed time including reader completion. First update starts
at connection attempt and has just one sample in each single-map step.
Gap percentiles pool intervals within connections, including quiet periods.

At 60 subscriptions the API still served reads at p95 49 ms, while the
median interval between map updates reached 516 ms. Each step sampled a
different part of the archive and changed both reader and map counts.
This is one local run with no estimate of maximum capacity or live C3.
This run used the original sequential reads and transposed Redis box
dimensions. The [viewport measurement](#map-viewport-cost) uses the corrected box
for both variants.

### Map stream continuity check

The original five steps checked for at least one matching update per
session. On 2026-12-14 a local test socket acknowledged the subscription,
sent one matching update and stayed open for 30 seconds. The original
script passed. The ten-second per-socket silence check made k6 exit 99
while all 30 HTTP requests succeeded.

A separate two-minute HSL replay at ×1 passed the new check with one
map and one reader, then 60 maps and 20 readers. The larger step received
968 matching updates and completed 576 HTTP reads with all 876 checks
passing. Other tests ran concurrently, so this run verifies the check
only. The timing table above uses the original run.

## Map viewport cost

On 2026-12-14, the [map benchmarks](../benchmarks/TransitPulse.Benchmarks/Program.cs)
ran on Windows 10 with an i7-6700HQ, .NET 10.0.16 and Redis 8.8.3 in Docker.
Run from the repository root with Docker available.

```powershell
dotnet run -c Release --project benchmarks/TransitPulse.Benchmarks -- --filter '*MapBenchmarks*' --job short --artifacts artifacts/map-bdn
```

The fixture fills the k6 box with a grid of vehicles. Redis takes height
before width in the .NET client. Swapping them lost 40 of 200 vehicles
on this grid. Setup checks both snapshots and a 20% update rate.
Reading includes GEOSEARCH, pipelined hashes and decoding. Diff starts
with two independent snapshots in memory. Neither includes SignalR sends.

| Vehicles | Operation | Mean (us) | Std dev (us) | Allocated (KiB) |
| ---: | --- | ---: | ---: | ---: |
| 200 | Read | 5809.36 | 813.93 | 513.22 |
| 200 | Diff | 17.44 | 1.28 | 8.09 |
| 500 | Read | 10494.63 | 1129.39 | 1271.48 |
| 500 | Diff | 44.29 | 1.92 | 16.83 |

The short job uses three measured iterations. The difference in scale
supports testing shared reads for identical queries. The absolute means
depend on Docker networking and host load.

### Sharing identical viewport reads

Repeat the [map load](#map-and-api-load) with the first two minutes of
the same HSL archive (2026-11-04 06:00 to 06:02 UTC, end exclusive) at
1x. Use the same GTFS snapshot, fresh storage and new Kafka topics for
each run. After the 1/1 warm-up, run only the 60/20 step. All connections
request the same box. The table follows execution order on 2026-12-14.

Both variants use the corrected Redis dimensions. The control reads
once per connection. The [updated ticker](../src/TransitPulse.Api/Map/MapDeltaTicker.cs)
shares one successful read per distinct feed, exact box and route filter
within each tick. Each connection computes its own delta.

| Read scope | Start (s) | GETs | GET p95 (ms) | First update p95 (ms) | Updates | Gap p50 / p95 / p99 (ms) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Connection | 50.6 | 600 | 60.8 | 577 | 3867 | 402 / 967 / 1043 |
| Query | 49.2 | 589 | 119.5 | 271 | 9947 | 107 / 687 / 1133 |
| Query | 49.3 | 594 | 103.2 | 275 | 10130 | 109 / 558 / 1099 |
| Connection | 49.3 | 600 | 63.5 | 561 | 3705 | 401 / 1148 / 1386 |

All four runs passed the continuity and HTTP checks with 60 observed
subscriptions and zero reported tick errors. Each processed 145,452 input
records and drained all four groups with an empty dead-letter topic.
Anomaly counts varied from zero to two across runs.

Sharing reduced the median and p95 gaps in both pairs. HTTP p95 increased
in both pairs and the p99 update gap increased in the first. The API sent
more than twice as many updates while serving reads. Measure HTTP costs
under mixed viewports before extrapolating. Distinct queries still require
separate reads. These intervals exclude source age and browser rendering.

### Mixed map viewports

On 2026-12-14, the [five-minute HSL replay](#map-and-api-load) ran at
1x with the API from #163. After the same 1/1 warm-up, keep `MAPS=60`
and `READERS=20`. Run [the script](../load/README.md) once per row with
`VIEWPORTS` set to the box count. Leave three seconds between steps.
Each box covers the same area with a different longitude offset.
The boxes overlap but only identical queries can share a read.

| Boxes | Start (s) | GETs | GET p95 (ms) | Shapes / events / incidents p95 (ms) | Updates | Gap p50 / p95 (ms) |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 49.1 | 582 | 124.9 | 84.2 / 150.7 / 125.5 | 10200 | 108 / 527 |
| 6 | 83.4 | 593 | 101.0 | 43.0 / 147.0 / 71.2 | 10067 | 110 / 489 |
| 60 | 117.6 | 600 | 52.4 | 27.4 / 68.7 / 37.5 | 3415 | 419 / 1240 |
| 60 | 151.7 | 600 | 62.1 | 23.2 / 69.7 / 38.7 | 3476 | 443 / 1165 |
| 6 | 185.9 | 600 | 50.8 | 21.8 / 58.6 / 21.3 | 11160 | 114 / 318 |
| 1 | 220.1 | 596 | 84.5 | 44.0 / 101.2 / 60.1 | 11580 | 104 / 324 |

All six steps reached 60 subscriptions and passed the HTTP and stream
checks. The observer saw no failed ticks. All four consumer groups drained
after 365,163 input records and the dead-letter topic remained empty.

With ten connections per box, the median gap stayed between 110 and
114 ms. With one connection per box, both medians exceeded
400 ms. Stop events had the highest HTTP p95 on every step. The two
six-box steps differed by 50 ms in aggregate HTTP p95. Each sampled a
different archive interval. The fixed-window comparison below isolates
the cost of reading the stop catalogue.

### Stop event request profile

On 2026-12-14, four local runs used the [map load](#map-and-api-load)
with a fresh API process, Redis, Kafka topics and database cloned from the
same GTFS import. Replay HSL at 1x from 2026-11-04 06:00 to 06:02 UTC,
end exclusive. Start the 1/1 warm-up at 15 seconds. At 50 seconds run
`MAPS=60 READERS=20` for 30 seconds. Set `VIEWPORTS` as shown below.
Both controls used the array cache from #163. Both later runs used the
immutable catalogue. All four passed the checks, processed 145,452 input
records and drained with an empty dead-letter topic.

| Cache | Boxes | Event GETs | Event GET p50 / p95 (ms) | All GET p95 (ms) | Map gap p50 / p95 (ms) |
| --- | ---: | ---: | ---: | ---: | ---: |
| Array | 1 | 197 | 40.4 / 117.5 | 111.5 | 107 / 683 |
| Array | 60 | 200 | 33.0 / 89.6 | 67.8 | 404 / 998 |
| Immutable | 1 | 200 | 6.0 / 26.4 | 27.9 | 105 / 514 |
| Immutable | 60 | 200 | 5.1 / 26.1 | 27.0 | 387 / 961 |

A diagnostic build recorded monotonic timestamps at handler entry, after
active snapshot resolution, after the cache lookup, after stop validation,
after reading events and after mapping the response. The table shows p95
milliseconds for each interval over the measured step. Handler time ends
before logging and HTTP serialization. Percentiles do not add up.

| Cache | Boxes | Snapshot | Cache | Validation | Events | Mapping | Handler |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Array | 1 | 15.11 | 92.824 | 0.015 | 10.37 | 0.009 | 113.19 |
| Array | 60 | 8.78 | 71.330 | 0.014 | 7.22 | 0.008 | 88.48 |
| Immutable | 1 | 7.99 | 0.031 | 0.032 | 11.99 | 0.008 | 21.03 |
| Immutable | 60 | 6.26 | 0.023 | 0.016 | 10.53 | 0.010 | 14.74 |

Each process loaded 8,404 stops once. The original local cache returned
new row objects on repeated reads. The [immutable snapshot](../src/TransitPulse.Api/GtfsCatalogueCache.cs)
lets callers reuse those objects and still checks the active version per
request. A separate restart against warm Redis returned identical stop data
without running the catalogue factory again. Stop 1020453 returned zero or
one event during these measurements. Each configuration ran once, so the
results do not establish performance for larger responses or live traffic.

### Live Helsinki source to browser

On 2026-12-14, Chrome accepted 18,114 changed observations between
18:59:32 and 19:02:36 UTC on the host clock. A single central Helsinki
viewport ended with 104 vehicles. The raw source-to-browser p95 of
1,607 ms was below the 2,000 ms C3 threshold in this off-peak window.

| Segment | p50 (ms) | p95 (ms) | p99 (ms) |
| --- | ---: | ---: | ---: |
| HSL observation to browser | 806 | 1607 | 2063 |
| Observation to Ingestor | 626 | 969 | 1258 |
| Ingestor to browser | 151 | 908 | 1269 |
| Ingestor to Redis write start | 91 | 833 | 1199 |
| Redis write start to API send | 59 | 113 | 150 |
| API send to browser | 1 | 4 | 7 |

The host clock was about 450 ms ahead of three NTP references checked
after the run. This may inflate the first two rows. No clock correction
was applied. The remaining intervals use the same host clock. Percentiles
are independent. No samples had missing stamps or fell outside 0–120 s.
The panel showed 1.35 s p95 for its final 2,000 samples.

The [×1 replay control](#map-cadence-at-normal-replay-speed) measured
999 ms p95 from scheduled release to browser. Its clock starts when an
archived record is due. The closest live interval starts at actual
ingestion (908 ms p95). Both end at browser acceptance before rendering.
The workload and Worker builds differ, so this comparison cannot isolate
a performance change.

Use the Release services from `2a0bbca`, the web probe from `39e9ad6`,
the 2026-12-05 HSL snapshot
and the 2026-12-14 service day. Start with empty Kafka topics and fresh
groups, then open the [live probe](../web/README.md#measuring-live-source-to-browser)
in headless Chrome 158 at 1280 × 800 before starting the full-mode Ingestor.
The settled viewport spanned 24.89318–24.98882° E and 60.15613–60.18586° N.
Only the four HSL position MQTT connections were enabled. The local Vite
preview used a blank background style and the API ran without an ETA
bundle or OTLP export. Repeat for about three minutes with a current
schedule and service day. Traffic varies by window.

API health passed and the dead-letter topic was empty. Four punctuality
requests for Boston and Bergen returned 404 on the Helsinki-only database.
This run does not cover three-city consumer lag during a weekday peak.

### Live Helsinki with a synchronized host clock

On 2026-12-16 the host clock was stepped to public NTP before the run
(median about 716 ms fast beforehand). Pre-run offsets against Cloudflare,
Google and Windows NTP were −5 / +12 / 0 ms; post-run +6 / +2 / +6 ms.
Chrome accepted 18,300 changed observations between 19:06:19 and
19:09:27 UTC. Raw source-to-browser p95 was 1,127 ms (p50 330 ms, p99
1,390 ms). No samples had missing stamps or fell outside 0–120 s.

| Segment | p50 (ms) | p95 (ms) | p99 (ms) |
| --- | ---: | ---: | ---: |
| HSL observation to browser | 330 | 1127 | 1390 |
| Observation to Ingestor | 166 | 678 | 1000 |
| Ingestor to browser | 145 | 850 | 1125 |
| Ingestor to Redis write start | 84 | 781 | 1040 |
| Redis write start to API send | 59 | 110 | 128 |
| API send to browser | 1 | 3 | 5 |

Versus the [unsynchronized window](#live-helsinki-source-to-browser)
(1,607 ms p95 with the host about 450 ms fast), most of the raw gap was
clock error. Internal ingestion-to-browser p95 stayed similar (850 ms vs
908 ms). Off-peak C3 (p95 &lt; 2 s) holds with a bounded clock. See also the
[synced evening three-city remasure](#synced-clock-three-city-evening-hour)
(1,197 ms raw p95) and the [peak](#peak-browser-latency) corrected 1,616 ms.

## Three-city live peak

On Tuesday 15 December 2026, the local Release stack at `cb3a56a` ran for
3,600.51 s starting at 14:00 UTC. Helsinki, Bergen and Boston shared one
pipeline. The browser followed central Helsinki only.

| Source | Input records | Published positions | Positions/s |
|---|---:|---:|---:|
| Helsinki HSL | 5,513,178 | 2,694,691 | 748.42 |
| Bergen Entur SKY | 120 | 87,882 | 24.41 |
| Boston MBTA | 240 | 135,551 | 37.65 |
| Total | | 2,918,124 | 810.48 |

Each HTTP record contains a batch. HSL supplied 1,531 MQTT messages/s,
close to the October estimate of 1,540. The combined published rate was
65% of the projected 1,240 positions/s. This run establishes behaviour at
810 positions/s. The [peak-hour ×10 replay](#peak-hour-at-ten-times-speed)
records the higher archive rate.

### Why HSL published fewer positions

The [deduplicator](../src/TransitPulse.Ingestor/Normalization/PositionDeduplicator.cs)
rejects any timestamp at or before the latest accepted time for a vehicle.
The original `duplicate` counter included late observations. **First-seen
late timestamps accounted for 93.5% of the increase in rejections** between
two Tuesday captures at 14:00 UTC.

| HSL records | 27 Oct 2026 | 15 Dec 2026 |
|---|---:|---:|
| Received | 5,542,643 | 5,513,178 |
| ODO or unusable coordinates | 53,488 | 55,808 |
| Same vehicle and time, matching topic and payload | 1,196,167 | 1,287,296 |
| Same vehicle and time, different topic or payload | 26 | 8,111 |
| First occurrence older than the running maximum | 31,448 | 1,467,272 |
| Accepted | 4,261,514 | 2,694,691 |
| Rejected by timestamp (repeats plus first-seen late) | 1,227,641 | 2,762,679 |

Of December's 8,111 changed repeats, 8,071 had different coordinates.
All were metro messages. Trams still accounted for 1,253,068 matching
repeats. The larger change was in buses, where first-seen late timestamps
rose from 13,248 to 1,222,758. Across all modes, 676,117 rejections equalled
the latest accepted timestamp and 2,086,562 were older.

For the December buses, the earlier observation trailed the latest
accepted observation by 16.003 s at the median and 45 s at p95. These are
differences between source timestamps. In 1,216,097 cases (99.5%) the
late observation had a strictly later receive time and the same direction
as the latest accepted one. Both used the same bus subscription. The
inversion was already visible at ingestion, before Kafka. These captures
cannot identify its upstream cause or establish how often it recurs.

To reproduce the classification, scan each hour independently in Parquet
row order, including the final 1,003 December records in the next UTC file.
Use the 14:00 UTC file for October. Do not sort by observation time.
Skip ODO, missing coordinates and values outside the latitude or longitude range. Use the MQTT topic's numeric owner
and vehicle, as in the [current normalizer](../src/TransitPulse.Ingestor/Feeds/Hsl/HslPositionNormalizer.cs).
For each vehicle and UTC `tst` in milliseconds, compare the BLAKE2b-128 digest
of UTF-8 topic, a zero byte and payload with the first occurrence. Count
a first occurrence older than the vehicle's running maximum separately.
The original [October repeat analysis](#hsl-repeats) used payload identity
on raw messages. Both columns here use the same filters and topic identity.
The October collector and December local capture had different network paths.

### Checking timestamp rejections against the live run

Run `TransitPulse.Ingestor --profile-positions <archive> 2026-12-15 2026-12-16`
on the isolated one-hour December capture, including both HSL files.
For every feed the accepted count matched the live run and the two
rejection counts summed to its original `duplicate` count.

| Feed | Accepted | `same_timestamp` | `out_of_order` | Original `duplicate` |
|---|---:|---:|---:|---:|
| HSL | 2,694,691 | 676,117 | 2,086,562 | 2,762,679 |
| MBTA | 135,551 | 30,916 | 0 | 30,916 |
| Entur | 87,882 | 588 | 408 | 996 |

The router compares only with the latest accepted time for each vehicle
in a feed. An equal time can carry a changed payload. Older reports
include repeated timestamps, which explains why HSL's `out_of_order`
count exceeds the 1,467,272 first-seen late observations identified
by tracking every timestamp offline.

### Live backlog and resource use

All four groups stayed stable across 838 live polls. The longest gap
between polls was 4.33 s. Lag includes processed records awaiting an
offset commit. The first poll with all four groups at zero came 3.53 s
after requesting ingestion shutdown. The next poll confirmed zero.

| Group | Final committed offset sum | Live lag p95 | Live maximum | Last live poll |
|---|---:|---:|---:|---:|
| Processor | 2,918,124 | 6,385 | 8,437 | 4,702 |
| Worker positions | 2,917,985 | 4,905 | 7,439 | 1,742 |
| Worker stop events | 103,464 | 240 | 307 | 99 |
| Worker anomalies | 6 | 0 | 1 | 0 |

Mean Processor lag declined from 3,666 records in the first ten minutes
to 3,125 in the last ten. Worker position lag averaged 2,656 and 2,128
respectively. Neither series showed sustained growth. The raw topic count
matched Ingestor. The enriched topic had 139 fewer records. The run did
not break down Processor rejection reasons. The dead-letter topic was empty.
All 103,416 distinct stop event IDs matched PostgreSQL exactly. The other
48 messages repeated IDs.

![One-minute lag, CPU and memory across the live hour](images/stage8-live-peak.png)

[Minute aggregates (CSV)](images/stage8-live-peak.csv) use minutes 1–60
from launch. Lag is in records. CPU percentages use one logical core as
100%. Each application sample uses the change in process CPU seconds
divided by elapsed seconds and the current working set. Docker reports
container CPU and memory separately. The table uses 240 samples during
ingestion, excluding one during drain. Peaks are individual sampled maxima.

| Component | Mean CPU (%) | Mean MiB | Peak MiB |
|---|---:|---:|---:|
| Ingestor | 43.3 | 343 | 505 |
| Processor | 31.3 | 250 | 309 |
| Worker | 28.7 | 51 | 68 |
| API | 9.4 | 50 | 93 |
| PostgreSQL | 25.0 | 2,097 | 2,106 |
| Redpanda | 49.7 | 893 | 977 |
| Redis | 11.4 | 36 | 43 |

The four processes averaged 1.13 cores and 694 MiB combined. Containers
averaged 0.86 cores and 3,026 MiB. These local samples exclude Chrome,
Vite, the monitoring tools and host overhead. They do not size the public host.

### Peak browser latency

Of 366,653 changed HSL observations received during ingestion, 13 were older
than the panel's 120 s cutoff. Among the remaining 366,640, source-to-browser
p50/p95/p99 were 1,223/2,376/3,915 ms. Ingestor-to-browser p95 was 1,073 ms
across all 366,653 updates. Measurement ends at SignalR receipt before paint.

The host was 751 ms ahead of the median NTP reference before the run and
768 ms ahead afterwards. Subtracting a linearly interpolated host offset per
accepted observation (same filter: 0–120 s) gives source-to-browser
p50/p95/p99 of **465 / 1,616 / 3,155 ms**. Ingestor-to-browser stays on the
host clock alone (1,073 ms p95). With that correction the peak window meets
C3 (p95 &lt; 2 s).

### Synced-clock three-city evening hour

On 2026-12-16 the host stayed within about ±30 ms of public NTP (median
~15 ms ahead before capture, ~31 ms after). A three-city live run started
at 19:46 UTC (evening Helsinki, not the Dec-15 weekday peak). Capture
produced **174,554** Helsinki source→browser samples over ~35.6 minutes
before the Processor stopped on a Redis `WAITAOF` timeout while saving a
checkpoint. Among those samples, source-to-browser p50/p95/p99 were
**387 / 1,197 / 1,983 ms**; ingestor-to-browser p95 was 1,000 ms. No
samples fell outside 0–120 s. Raw p95 under 2 s with a synchronized clock
matches the corrected Dec-15 peak figure and the off-peak synced Helsinki
window.

### Repeating the three-city run

1. Build the Release services and web client at `cb3a56a`. This run used
   Windows, an i7-6700HQ and Docker Desktop. Start the storage services
   described in the [connected replay setup](#sampling-and-reproduction)
   with fresh storage, topics and groups. Use one Redpanda core and 1 GiB
   of broker memory. Leave Telegram, OTLP and the ETA bundle disabled.
2. Run `tools/fetch-gtfs-snapshots.ps1` and let Worker import all three
   feeds. The measured snapshots were fetched on 15 December at 13:14 UTC.
   Set Processor `Schedule:Feeds` to HSL, Entur SKY and MBTA with their
   [AppHost time zones](../src/TransitPulse.AppHost/AppHost.cs). Set
   `Schedule:ServiceDate` to the measurement day. Wait for all three schedule
   loads, API health and four stable consumer groups.
3. Subscribe the [Helsinki browser probe](#live-helsinki-source-to-browser)
   before starting ingestion. Check the host against Cloudflare, Google and
   Windows NTP before and after the hour. Run Ingestor in `full` mode with
   only the four HSL position connections, `entur-sky-vm` every 30 s and
   `mbta-vp` every 15 s. Use a separate archive root.
4. Sample the four groups with `rpk group describe --format json` every
   4.3 s. Sum log-end offsets minus committed offsets across partitions,
   treating unset offsets as zero on these fresh topics. Capture process
   counters and `docker stats --no-stream` about every 15 s. Group samples
   by elapsed minute. Average resource values and retain mean and maximum
   lag for each group. Use linear interpolation for percentiles.
5. After one hour stop Ingestor gracefully, verify its per-feed totals,
   then wait for two consecutive zero-lag samples. Compare distinct
   `events.stop` IDs with `public.stop_events.id`. For browser statistics
   include only updates received during the ingestion window. Future live
   windows will have different inputs.

## ETA holdout for eta-lgbm-v2

The map and the archive replay serve `eta-lgbm-v2`. This section records the
held-out comparison for that same model.

**Model:** native LightGBM file with SHA-256
`42dde63acec69bc20a005cc0307a0225f820f1a01898c6c294f07233118e2991`.
Training finished on 20 Dec 2026 with Python 3.13.2, LightGBM 4.6.0 and
NumPy 2.2.6. The selected configuration is 31 leaves and 250 rounds.
The ONNX bundle used by the demo is the export of that file.

**Data:** the city-training plan with the frozen split. Helsinki keeps the
2 Dec 2026 08:15–08:35 UTC holdout. Boston holdout hours are 1, 2 and 4 Dec.
Bergen holdout hours are 1 and 2 Dec. Bergen labels use a 60-second stop gap.
A forecast is paired only when the model, schedule plus current delay and the
official forecast were all available at the decision time. MAE is in seconds.

**How:** on 24 Dec 2026 the saved model was scored again on the same holdout
rows. Dataset SHA-256 values matched the training manifest. The recomputed
paired MAE matched the training `evaluation.json` exactly. The machine was
Windows 10 with an Intel Core i7-6700HQ. The same day, `VerifyEtaOnnx`
checked the demo bundle: 28,677 fixtures, 28,676 with missing inputs,
maximum .NET error 1.14 × 10⁻¹² s.

| Holdout | Eligible | Paired | Model MAE | Schedule + delay MAE | Official MAE | Model within 60 s | Official within 60 s |
|---|---:|---:|---:|---:|---:|---:|---:|
| All cities | 28,670 | 22,208 | 38.6 | 73.5 | 43.3 | 83.9% | 79.4% |
| Helsinki | 7,562 | 6,678 | 20.2 | 35.1 | 34.3 | 94.2% | 85.9% |
| Boston | 19,615 | 14,544 | 46.4 | 92.7 | 46.7 | 79.4% | 76.4% |
| Bergen | 1,493 | 986 | 48.5 | 50.6 | 54.3 | 80.3% | 79.8% |

On all 28,670 labeled holdout rows the model MAE is 42.9 s, including rows
where a baseline is missing.

### Horizons

Horizons group paired forecasts by the observed time to arrival.

| Holdout | Horizon | Paired | Model | Schedule + delay | Official |
|---|---|---:|---:|---:|---:|
| All cities | 0–2 min | 18,952 | 22.5 | 56.6 | 33.6 |
| All cities | 2–5 min | 2,407 | 96.9 | 126.7 | 82.3 |
| All cities | 5–10 min | 532 | 179.9 | 225.9 | 108.9 |
| All cities | 10–20 min | 243 | 292.6 | 394.3 | 193.9 |
| All cities | 20–30 min | 74 | 430.8 | 517.7 | 295.9 |
| Helsinki | 0–2 min | 6,201 | 16.2 | 31.5 | 31.4 |
| Helsinki | 2–5 min | 422 | 65.8 | 57.3 | 67.0 |
| Helsinki | 5–10 min | 38 | 108.4 | 93.0 | 103.8 |
| Helsinki | 10–20 min | 14 | 174.6 | 606.7 | 157.0 |
| Helsinki | 20–30 min | 3 | 44.9 | 972.8 | 46.2 |
| Boston | 0–2 min | 12,003 | 25.9 | 71.5 | 35.1 |
| Boston | 2–5 min | 1,810 | 103.8 | 145.4 | 85.2 |
| Boston | 5–10 min | 453 | 177.0 | 236.7 | 103.2 |
| Boston | 10–20 min | 211 | 313.7 | 405.6 | 184.7 |
| Boston | 20–30 min | 67 | 451.3 | 514.4 | 260.1 |
| Bergen | 0–2 min | 748 | 20.0 | 26.9 | 27.4 |
| Bergen | 2–5 min | 175 | 100.1 | 100.8 | 88.5 |
| Bergen | 5–10 min | 41 | 277.7 | 230.4 | 176.5 |
| Bergen | 10–20 min | 18 | 137.4 | 96.0 | 329.8 |
| Bergen | 20–30 min | 4 | 375.4 | 231.4 | 1,081.6 |

The 0–2 minute band holds 18,952 of the 22,208 paired rows. On the longer
horizons the official forecast often has the lower error. Helsinki schedule
plus delay is closer in the 2–5 and 5–10 minute bands. The Helsinki 10–20
minute result uses 14 forecasts. The earlier `eta-lgbm-v1` Helsinki table
remains in the [stage 6 notes](stages/stage-6.md#published-helsinki-holdout-results).
