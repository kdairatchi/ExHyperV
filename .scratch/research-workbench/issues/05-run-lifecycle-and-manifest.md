# 05 — Run lifecycle, run.json manifest, UTC + run IDs (T10, promoted)

Status: implemented and qualified, uncommitted (verified 2026-12-29: ResearchRunService + run manifest + T10a/b/c MCP surface)
Type: task
Slice: 1a
Original ID: T10
Blocked by: 01, 02
Size: M

## Outcome

Create run IDs (UUIDv7 for temporal sortability), record UTC timestamps,
accumulate steps and results into an in-memory `RunContext`, and serialize
to `run.json` using canonical JSON. No evidence bundle yet (T09). No MCP
wiring yet (T10).

## Files to touch

New under `src/ExHyperV.Core/Research/Runs/`:

- `IResearchRunService.cs`
- `ResearchRunService.cs`
- `RunContext.cs`
- `RunManifest.cs`
- `RunStepRecord.cs`
- `RunResultRecord.cs`
- `UuidV7.cs` (local helper — small; later promote to `Common/`)

Compose from:

- `Infrastructure/Diagnostics/LogRecord` + `RollingLog` for structured run log.
- `Infrastructure/Diagnostics/FlightRecorder` for timing.
- `Common/Results/ApiResponse` for outcomes.

Tests at `src/ExHyperV.Core.Tests/Research/Runs/`:

- `ResearchRunServiceTests.cs` — manifest determinism (same inputs → same
  bytes after stripping timestamps), UUIDv7 monotonicity within 1 µs,
  `RunContext` immutability of appended records.

## Test expectations

- `run.json` includes: `runId`, `schemaVersion`, `utcStarted`, `utcEnded`,
  `profileId`, `profileRevision`, `resolvedProfileSha256`, `vmId?`,
  `imageId?`, `imageSha256?`, `toolVersions[]`, `inputs[]`, `steps[]`,
  `results[]`, `taxonomyLinks[]`, `redactionStatus`, `scopeRecordId?`.
- Fields `vmId`, `imageId`, `imageSha256` may be null in Slice 1a (no lab).
- `redactionStatus = "not-applied"` in Slice 1a (fixed; T11 will update).

## Notes

- Do not pull `System.Diagnostics.Activity` — use `FlightRecorder`.
- Clock is injected via `TimeProvider.System` for testability.
- Defer evidence bundling to 09. This ticket just produces an in-memory
  manifest + its JSON bytes.
