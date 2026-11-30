# Digitraffic traffic-message fixtures

Real HTTP response from Fintraffic Digitraffic
`GET /api/traffic-message/v1/messages?situationType=TRAFFIC_ANNOUNCEMENT&includeAreaGeometry=false`,
captured 2026-11-30.

- `traffic-announcements.json` — FeatureCollection body as archived by the Ingestor (decoded gzip, unchanged JSON).

Source: Fintraffic / digitraffic.fi, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The v1 traffic-message
API is deprecated and scheduled for removal on 2027-04-13; the Ingestor still uses this filtered v1 URL because it
returns Point/null geometries without multi-megabyte area polygons. Migrate to v2 before that date.
