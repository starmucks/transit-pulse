# 0020. Train ETA offline and serve ONNX in the API

- **Status** — Proposed
- **Date** — 2026-12-06

## Context

Arrival prediction uses a LightGBM model trained offline on chronological archive replays.
The [modular monolith](0009-build-a-modular-monolith-with-four-deployable-units.md) assigns
internal prediction calls to the existing API. The replay already defines a versioned
next-stop feature schema. The Redis map projection has a narrower scope and omits the
scheduled next-stop occurrence and progress required by that schema.

## Decision

Train and evaluate in Python, then load one verified ONNX bundle at API startup when
configured. The bundle contains the model, feature schema, training manifest and
checksums. Internal callers send named features from a point-in-time snapshot, the
schema version, decision time and scheduled stop occurrence through gRPC. The API
orders the tensor by the verified schema and returns ETA seconds, predicted arrival
time and model version.

Optional features can be omitted. An incomplete required snapshot returns
`FAILED_PRECONDITION`. A disabled model returns `UNAVAILABLE`. An unsupported schema
or malformed input returns `INVALID_ARGUMENT`. The caller supplies features according
to the replay's availability rules.

## Alternatives considered

- Serve LightGBM through a separate Python process. This introduces another deployable
  unit and a network call for inference.
- Assemble the input from the map's Redis projection at request time. The projection
  would need to retain schedule progress and additional context, and its thinned
  cadence would affect feature availability.

## Consequences

The API reuses one CPU inference session and needs the bundle in its deployment
configuration. Changes to required fields, order, units or missing-value behavior need
a matching feature schema and model bundle. The parity check exercises the same
encoder and inference path used by the API. Internal callers own the construction
of the point-in-time snapshot.
