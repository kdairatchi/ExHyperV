# 04 — ResearchPreflight composing host probes (T4)

Status: ready-for-agent
Type: task
Slice: 1a
Original ID: T4
Blocked by: 01
Size: M

## Outcome

Given a `ResolvedProfile`, run host-side preflight: Hyper-V role present +
enabled, free disk ≥ `resources.diskGB + headroomGB`, free RAM ≥
`resources.memoryMB + headroomMB`, virtual switch available (for `private`
and `networked` isolation modes), IOMMU state compatible when
`passthrough[]` is non-empty, baseline VHDX path exists if supplied and
SHA-256 matches `baseImage.sha256`.

Fail closed. Emit a structured `PreflightReport` with per-check status
(`Pass | Fail | Warn`) and a `BlockingIssues[]` list.

## Files to touch

New under `src/ExHyperV.Core/Research/Preflight/`:

- `IResearchPreflight.cs`
- `ResearchPreflight.cs`
- `PreflightReport.cs`
- `PreflightCheck.cs`

Compose (do not re-query WMI) from:

- `Management/Host/HyperV/HyperVEnvironmentInspector`
- `Management/Host/HyperV/HostIommuProbe`
- `Management/Host/Memory/*`
- `Management/Host/Storage/*`
- `Management/Host/Network/*`
- `Infrastructure/Diagnostics/HostBaseline`
- `Common/IO/*` for hashing `baseImage.path` (helper added here if absent)

Tests at `src/ExHyperV.Core.Tests/Research/Preflight/`:

- `ResearchPreflightTests.cs` with fakes for each probe. Table-driven: one
  failing probe → report fails on that check and no others.

## Test expectations

- No real WMI calls in tests. All probes are interfaces with fakes.
- Fail-closed assertion: any `Fail` in `BlockingIssues[]` sets overall
  `Status = Blocked`.
- SHA-256 check uses streaming hash so large VHDX files do not load into
  memory.

## Notes

- Hashing helper: if `Common/IO` has no streaming SHA-256 wrapper, add one
  here as `Common/IO/StreamHashing.cs` (small). Do not re-implement
  `SHA256.Create()` elsewhere in later tickets.
- Headroom defaults (disk 10 GB, RAM 512 MB) live on `PreflightOptions`.
