# 0021. Allow a longer stop gap for Entur

- **Status:** Accepted
- **Date:** 2026-12-20

## Context

`StopDetector` emits no stop event when two positions of a vehicle are more than 30 seconds
apart. That threshold was checked against HSL stop events and kept for the shared detector.
Helsinki positions in the 2026-11-17 08:00 UTC hour had a median observation gap of 1.0 s.
Boston positions in the 2026-11-17 13:00 UTC hour had a median gap of 16 s, and 7.8% of gaps
exceeded 30 s. Bergen SIRI-VM positions in the 2026-11-09 08:00 UTC hour had a median gap of
31.3 s; 61.1% of gaps exceeded 30 s and 3.3% exceeded 60 s.

The same detector writes the arrival labels used by the ETA experiment. On the Bergen
2026-11-09 08:00–09:00 UTC window, the 30-second gap produced 230 arrivals and 209 labeled
rows. Raising the gap to 60 seconds produced 1,195 arrivals and 881 labeled rows. The
Helsinki 2026-11-09 08:15–08:25 UTC window kept 17,342 arrivals and 3,631 labeled rows.

## Decision

Keep the default stop gap at 30 seconds. Use a 60-second gap only for `entur-sky` vehicles,
including after a Processor checkpoint restore. Helsinki and Boston stay on the default.

## Alternatives considered

- **Keep 30 seconds for every feed.** Preserves the HSL-checked detector, but drops most
  Bergen stop events and leaves too few arrival labels for that city.
- **Raise the gap to 60 seconds for every feed.** Recovers Bergen events, and also changes
  Boston detections: the same experiment raised Boston arrivals on 2026-11-17 13:00–14:00 UTC
  from 12,750 to 13,113. Helsinki does not need the longer gap.
- **Use the longer gap only while building ETA labels.** Training and live detection would
  then disagree, so a served forecast would see different next stops and delays than the model.

## Consequences

Bergen arrival labels and live stop events become denser, and a later observed arrival can
supply the delay feature more often. An interpolated Bergen event time can be coarser than
an HSL event, because the two positions may be up to 60 seconds apart. Punctuality and
incident logic that consume Bergen stop events will see more events than under the
30-second gap. The HSL comparison that approved the original thresholds is unchanged.
