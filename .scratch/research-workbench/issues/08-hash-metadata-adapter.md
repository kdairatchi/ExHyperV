# 08 — HashMetadataAdapter (host-side; T7)

Status: implemented and qualified, uncommitted (verified 2026-12-29: used by T10c end-to-end tests against real file bytes)
Type: task
Slice: 1b
Original ID: T7
Blocked by: 05
Size: S

## Outcome

A host-side adapter that, given a researcher-supplied PE file path, emits
`AdapterRunResult` with:

- `artifacts`: one `metadata.json` with SHA-256, size, mtime, PE header
  summary (machine, timestamp, subsystem, `IMAGE_DLL_CHARACTERISTICS`
  flags like `HIGH_ENTROPY_VA`, `DYNAMIC_BASE`, `NX_COMPAT`, `GUARD_CF`),
  section table summary (name, virtual size, characteristics), import
  DLLs list (names only in v0.1), export count, resource types list.
- `claimType = ClaimType.Observation`
- `confidence = 1.0` (a hash is a hash)
- `summary`: one-line `"PE64 x86_64, 12 sections, 42 imports, CFG enabled"`.

Host-side means: file is opened from the host filesystem, read with
`FileStream`, no execution. Guest execution comes later.

## Files to touch

New under `src/ExHyperV.Core/Research/Adapters/HashMetadata/`:

- `HashMetadataAdapter.cs`
- `PeHeaderReader.cs` — minimal reader using `System.Reflection.PortableExecutable`
  (BCL; already available on net11.0).

New under `src/ExHyperV.Core/Research/Abstractions/`:

- `IToolAdapter.cs`
- `AdapterContexts.cs` — `AdapterPreflightContext`, `AdapterRunContext`,
  `AdapterCollectContext`, `SanitizeContext`, `CleanupContext`.
- `AdapterResults.cs` — `AdapterRunResult`, `EvidenceCollection`,
  `SanitizationReport`, `ClaimType`, `ToolMetadata`, `ArtifactRef`,
  `TaxonomyLink`.

Test fixtures at `src/ExHyperV.Core.Tests/Research/Adapters/Fixtures/`:

- `hello.exe` — a tiny, obviously-owned PE we build in a `Fixtures` step
  at test init (via `csc` or a prebuilt committed under tests/).

Tests at `src/ExHyperV.Core.Tests/Research/Adapters/`:

- `HashMetadataAdapterTests.cs` — expected SHA-256 for fixture; expected
  PE field values; adapter never writes outside its workspace.

## Test expectations

- `ClaimType` is `Observation` or `Hypothesis` — adapter must not emit
  `Confirmed`. Contract-level test asserts this.
- Reading a non-PE file produces `AdapterRunResult` with
  `ClaimType = Hypothesis` and `summary = "Not a PE binary"`.
- No .NET reflection used on the sample. `PortableExecutable` reader only.

## Notes

- Do not pull `AsmResolver` or `dnlib` yet. BCL covers v0.1a.
- Ships behind no feature flag. Always available.
