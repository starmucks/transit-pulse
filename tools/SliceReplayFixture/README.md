# SliceReplayFixture

Builds an HSL route archive hour + matching GTFS slice from the author's full
local archive (default `D:\TransitPulse`). Defaults rebuild the committed
`tests/TransitPulse.Replay.Tests/Fixtures/hsl-tram-9-hour` window (06Z).

```powershell
dotnet run --project tools/SliceReplayFixture -c Release
# or: -- [--from ISO] [--to ISO] <archiveRoot> <gtfsZip> <outputDir> [routeId...]
```

`deploy/demo/prepare-golden.ps1` calls this with `--from/--to` for the three-city
demo hour (14Z). Not part of CI.
