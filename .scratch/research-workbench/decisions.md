# Research Workbench — Decisions

Lightweight ADRs for the v0.1 effort. Promoted to `docs/adr/` by
`/domain-modeling` once the design-of-record stabilizes.

---

## ADR-001 — Issue tracker is local markdown

**Status:** accepted · **Date:** 2026-12-29

**Context.** GitHub Issues are disabled on `kdairatchi/ExHyperV`. The Matt
Pocock engineering skills need a tracker.

**Decision.** Issues live as markdown files in `.scratch/<effort>/`. Convention
recorded in `docs/agents/issue-tracker.md`.

**Consequences.** `/triage`, `/to-tickets`, `/wayfinder`, `/implement` all read
and write these files. No `gh issue create` calls.

---

## ADR-002 — Research interfaces live under `Research/Abstractions/`

**Status:** accepted · **Date:** 2026-12-29

**Context.** The paste proposed `Core/Contracts/Research/` for runtime
interfaces. Verification showed `Core/Contracts/**` is excluded from compile
(`<Compile Remove="Contracts\**" />` in `ExHyperV.Core.csproj`) because it's
a documentation generator subdirectory.

**Decision.** All runtime research interfaces, POCOs, and records go under
`src/ExHyperV.Core/Research/Abstractions/`, compiled as part of `ExHyperV.Core`.
The `Contracts/` directory is left alone.

**Consequences.** Namespace is `ExHyperV.Core.Research.Abstractions`.
`InternalsVisibleTo` for Mcp, Server, and Core.Tests already covers this,
so MCP tool handlers can reference internals if needed.

---

## ADR-003 — Profile validation is hand-rolled, not `JsonSchema.Net`

**Status:** accepted · **Date:** 2026-12-29

**Context.** No JSON-schema library is referenced in the solution. Core
publishes with `PublishTrimmed=true; TrimMode=full` and
`JsonSerializerIsReflectionEnabledByDefault=false`. Adding a reflection-
heavy schema lib would need trimmer roots and risks surprising failures
after `dotnet publish -c Release`.

**Decision.** v0.1 validates profiles with a hand-written validator over
`System.Text.Json` typed records. The `profile.schema.json` file is shipped
as **documentation**, not a runtime dependency. If a future effort needs
broader schema support, we can revisit and add `JsonSchema.Net` with
explicit trimmer roots.

**Consequences.** `ProfileLoader` returns `ApiResponse<Profile>`-style
results (reusing `Common/Results/ApiResponse`). Validator logic lives in
`ProfileValidator`. Schema file lives at
`research/profiles/profile.schema.json` for humans and external tools.

---

## ADR-004 — `baseImage` is researcher-supplied in v0.1

**Status:** accepted · **Date:** 2026-12-29

**Context.** The paste asked whether we curate a baseline VHDX in-repo.
Curation drags in provenance, guest-agent readiness, no-sample-residue
guarantees, and in the Quick Create path a Microsoft EULA.

**Decision.** v0.1 ships no baseline image. The profile schema requires
`baseImage.{id, version, sha256}`; the researcher supplies values when
calling `research_plan` or when authoring an overlay profile. Runs record
the hash in `run.json` for reproducibility.

**Consequences.** No binaries in the repo. No EULA. T5 (`LabService.CreateAsync`)
wires whatever `baseImage` the resolved profile carries. A later effort may
curate a signed baseline VHDX.

---

## ADR-005 — Slice split at the VM boundary

**Status:** accepted · **Date:** 2026-12-29

**Context.** The paste proposed landing T1–T8, T10, T11 as the first slice.
That's ~9 tickets across schema, preflight, lab creation, lab reset,
adapters, evidence, redaction, runs, and MCP wiring.

**Decision.** Split at the VM boundary.

- **Slice 1a** (reviewable): T1–T4 + T10. Additive, no `VirtualMachines/Instances`
  changes. Profile schema + loader + resolver + preflight + run lifecycle.
- **Slice 1b** (reviewable): T5–T8 + T11. Touches `Instances/Creation` and
  `Instances/Deletion`; wires MCP tools and evidence.
- **Slice 1c** (reviewable): T12. Manual-handoff descriptors.

**Consequences.** Three smaller PRs instead of one large one. The highest-
risk work (VM lifecycle) lands with a clean checkpoint behind it.

---

## ADR-007 — Research types share a single flat `ExHyperV.Research` namespace

**Status:** accepted · **Date:** 2026-12-29

**Context.** My first pass used `ExHyperV.Core.Research.Abstractions` and
`ExHyperV.Core.Research.Profiles`. Survey of the Core project confirmed
the convention is **subsystem-flat**: `ExHyperV.ConsoleIpc`,
`ExHyperV.Services`, `ExHyperV.Models`, `ExHyperV.Tools`,
`ExHyperV.Infrastructure.Interop`. The project name (`ExHyperV.Core`) never
appears in a namespace. Folders organise code; namespace is a single flat
bucket per subsystem.

**Decision.** All Core research types — records, interfaces, services,
future adapters, evidence, runs, taxonomy — live under the single flat
namespace `ExHyperV.Research`. Subfolders (`Abstractions/`, `Profiles/`,
`Labs/`, `Runs/`, `Evidence/`, `Adapters/`, `Preflight/`, `Taxonomy/`) are
visual organisation only.

**Consequences.** Matches the `ExHyperV.ConsoleIpc` precedent. One `using`
statement from any consumer. ADR-002 (interfaces live under
`Research/Abstractions/`) still holds for file placement; this ADR only
decides namespace.

---

## ADR-008 — Future UI work follows the existing ExHyperV design-token system

**Status:** accepted · **Date:** 2026-12-29

**Context.** The Research Workbench is backend-only in Slice 1a and 1b.
A future slice will add an `ExHyperV.App` Research page. The project has a
living visual language anchored in `Assets/Styles.xaml` + `Tokens.json`,
synchronised with `ExHyperV.WoW` and the website via
`node website/scripts/sync-exhyperv-wow.mjs --check` and
`Generator --check`. `AGENTS.md` makes these synchronisation gates part of
the review contract.

**Decision.** Any Research UI work in `ExHyperV.App` or `ExHyperV.WoW`
MUST:
- Draw colours, typography, spacing, radii, and motion timings from the
  existing design tokens. No ad-hoc hex codes, pixel values, or ease
  curves in a Research view.
- Reach `Core` only through `ExHyperV.App/Backend/` (existing boundary;
  `AppStructureTests` enforces it).
- Respect the `*.resx` punctuation rule (no `;`, `；`, `·`) and zh/en key
  symmetry.
- Pass `Generator --check`,
  `node website/scripts/sync-exhyperv-wow.mjs --check`, and
  `npm --prefix src/ExHyperV.WoW test` as part of the same change.

The Research view should feel of a piece with the existing pages —
not a bolted-on utility. Specific guidance (kept for the UI slice brief):
quiet chrome, strong information density, clear state transitions
between `planning → provisioning → running → captured → reset`, and
every destructive gate rendered as a confirmation with the token name
visible so the researcher knows exactly what they are acknowledging.

**Consequences.** No slice-1 code depends on this; it exists so the UI
slice brief can reference it instead of re-deriving the constraint.

---

## ADR-006 — MCP tools follow the existing `[McpServerTool]` + `[CoreBinding]` pattern

**Status:** accepted · **Date:** 2026-12-29

**Context.** `Mcp/Catalog/` contains only `OsCatalogService.cs`. The real
MCP tool surface is flat files in `Mcp/Tools/*.cs`, registered by
`ToolRegistry` via attribute discovery. The `[CoreBinding]` attribute links
each tool to a Core method for the API catalog.

**Decision.** Research MCP tools live in a new file
`src/ExHyperV.Mcp/Tools/ResearchTools.cs`. Each handler carries
`[McpServerTool(Name = "research_...", Title = "...", ReadOnly = ...)]`
and `[CoreBinding(typeof(IResearch*), nameof(X), ...)]`. No new folder
under `Mcp/`.

**Consequences.** Research tools appear in the same discovery, authorization,
and contract-verification pipeline as `vm_*`, `guest_*`, and `os_*` tools.
No new registration code.

## Run and lab manifest staging

Run and lab updates write an exclusive staging file named
`.<manifest name>.<unique ID>.writing` next to the final manifest. The writer
flushes and closes the staging file before replacing the final file. It
removes its staging file after ordinary failure or cancellation. Cleanup
is best effort when the filesystem denies removal. Process termination
can leave an orphaned staging file. Readers open the final manifest with
delete sharing so the file handle permits replacement where the filesystem
supports it.
The staging suffix is shared with evidence publication. A retry can
clean up an orphaned staging file instead of including it in the evidence
checksum inventory. Active local operations on a run share its transaction
with evidence finalization.

## R-06 — Per-operation effective-settings snapshot (2026-12-31)

**Status:** accepted · **Scope:** `ProfileResolver` only in this slice.

**Context.** `ResearchSettings.Default` was registered as a DI singleton
and injected into every consumer at construction. Overlay writes made
via `IResearchSettingsService` persisted to disk but were invisible to
long-lived consumers for process lifetime.

**Decision.** Consumers that enforce policy sensitive to overlay drift
depend on an **internal** `IResearchSettingsAccessor` instead of a
frozen `ResearchSettings`. Each policy-enforcing operation calls
`GetCurrentAsync()` **once** at its start and uses the returned snapshot
for the remainder of that operation, so (a) a mid-operation overlay
write cannot retroactively change a decision already in flight and
(b) the next operation observes the overlay write without a process
restart. The `IResearchSettingsAccessor` interface is `internal` to
avoid widening Core's public contract; `InternalsVisibleTo` already
covers every in-process caller.

**First consumer to migrate.** `ProfileResolver`:
- New internal constructor `ProfileResolver(IResearchProfileStore, IResearchSettingsAccessor)`.
- `ResolveAsync` reads one snapshot at operation start and threads it
  through `ComposeAsync`, profile validation and
  `ProfileSettingsApplier.ApplyTightenOnly`.
- Existing public constructors (frozen settings) are retained;
  callers that do not need overlay drift observation stay on them and
  document "policy drift is immaterial for this path".

**Consumers NOT migrated in this slice.** `ResearchLabService`,
`ResearchRunService`, `ResearchEvidenceService`,
`ResearchCompletionStore`, `HashMetadataAdapter`. These keep their
constructor-time snapshot: their current policy decisions (e.g.
`MaxCheckpointsPerLab` cap, transaction timeout, retention) have no
overlay setter exposed by the MCP toolset today (R-06 negative
control), so drift is unobservable from the production surface. A
follow-up slice can migrate any of them once a corresponding setter
lands.

**Pinned invariants.** `SafetyPolicy.IsInvariant` remains the single
authoritative check; the accessor-backed path does not create a
second decision point. `SetSafetyOverrideAsync` still rejects
invariant codes at the service boundary before any overlay file
lands on disk.

**Regression tests.** Five tests in
`src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchSettingsWiringTests.cs`
pin the five acceptance criteria from
`.scratch/research-workbench/remediation/R-06-effective-settings-wiring.md`.
All five green. No public Core surface added; internal types visible
through `InternalsVisibleTo`.

**2026-12-31 (third) — inventory follow-up slice.** A second pass
through every production settings consumer (see
`codex-next-session-handoff.md` for the full table) established
that `ProfileResolver` is the ONLY consumer today that reads a
field mutable via the exposed setter surface
(`SetSafetyOverrideAsync`, `SetAllowedValuesAsync`). Every other
consumer (`ResearchLabService`, `ResearchRunService`,
`ResearchEvidenceService`, `ResearchCompletionStore`,
`HashMetadataAdapter`) reads only `Paths.*` or `Limits.*` — neither
has an MCP setter today, so migrating them would change zero
observable behaviour while widening the regression surface. Three
additional tests landed to close the acceptance gap without
migrating NOT-ELIGIBLE consumers:

- `ResolveAsync_SurfacesAccessorFailure_WithoutCrashingOrFallingBackToDefaults`
  pins "invalid or unreadable settings handling" (malformed overlay
  yields Fail at the consumer, never a silent Default fallback).
- `ProductionDi_WiresProfileResolverThroughAccessor_NotFrozenSettings`
  asserts the real `ServiceCollection` composition (mirroring
  `Program.cs`) produces a resolver that observes overlay writes.
- `Inventory_OnlyProfileResolverReadsOverlayControllableFields_FromProductionCode`
  is the inventory pin: any new Core file outside
  `Research/Profiles`, `Research/Settings`, `Research/Abstractions`
  that reads `Safety.GetSeverity` or `Enums` makes this test red,
  which is the trigger for the next migration slice.

All eight tests green. No new public Core surface. Contract
fingerprint untouched.

## R-06 fourth slice — enforcement wiring (2026-12-31)

**Status:** REVIEW · **Scope:** four enforcement paths; path-only
consumers untouched.

**Context.** The third-slice inventory concluded no other consumer
was eligible. That read conflated "no MCP setter today" with "no
enforcement". User directive 2026-12-31 (fourth) corrected this:
enforcement must still flow from effective settings regardless of
setter exposure, and four enforcement paths were called out by
name.

**Decision.** Migrate the four named enforcement paths to the
accessor-backed snapshot pattern already used by `ProfileResolver`;
leave path-only consumers frozen (no evidence yet of a supported
mutable-path mechanism):

1. **`ResearchLabService.CreateCheckpointAsync`** — per-operation
   snapshot read at the top of the method; cap check uses
   `operationSettings.Limits.MaxCheckpointsPerLab`, before any
   backend call.
2. **`HashMetadataAdapter.RunAsync`** — per-operation snapshot
   read at the top of the method; size check uses
   `operationSettings.Limits.MaxAdapterInputBytes`, before the
   hash stream opens.
3. **`ResearchProfileTools.Get`** — re-validate the fetched
   profile against `IResearchSettingsService.LoadAsync`'s
   current snapshot (the public seam the internal accessor
   wraps); overlay promotions reach direct profile-get without
   a restart.
4. **`ResearchSettingsLoader`** — catch `IOException` and
   `UnauthorizedAccessException` in all three overlay readers
   and return Fail with a settings-layer dotted code; never
   silently fall back to defaults.

**Consumers NOT migrated.** Any consumer whose policy is expressed
only through `Paths.*` stays frozen. The inventory test
(`Inventory_OnlyProfileResolverReadsOverlayControllableFields_FromProductionCode`)
is now narrower — it still fires when a *non-migrated* consumer
starts reading overlay-controllable fields without migrating.
Updated expectation: `ResearchLabService`, `HashMetadataAdapter`,
`ResearchProfileTools` now also take accessor-backed ctors.

**Cancellation preserved.** `OperationCanceledException` is NOT
caught by the loader's new handlers — cancellation continues to
propagate as OCE, never converted to an ApiResponse.Fail. The
R-06 test `CancelledToken_PropagatesCancellation_NoSilentFallback_Checkpoint`
pins this.

**Tightening-only preserved.** `ProfileSettingsApplier.ApplyTightenOnly`
still refuses a profile proposing a looser limit
(`maxAdapterInputBytes = 16` over a global `= 4` → Fail with
`profile.settings.limits.maxAdapterInputBytes.loosenRefused`).
The fourth slice adds no new path that could loosen enforcement.

**Public Core surface.** Unchanged. The new
`HashMetadataAdapter(IResearchSettingsAccessor)` and
`ResearchLabService(_, _, IResearchSettingsAccessor)` constructors
are `internal`; `IResearchSettingsAccessor` remains `internal`.
The only signature widening is
`ResearchProfileTools(IResearchProfileStore, ProfileResolver, IResearchSettingsService)`
in `ExHyperV.Mcp` — not Core.

**Regression tests.** 11 tests in
`src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchSettingsEnforcementTests.cs`
pin the four corrections plus the T1-T8 acceptance set. All 11
green. Full Core suite 2,071 / 2,041 / 0 / 30. MCP 261 / 250 /
11 / 0 (same pre-existing 11). Generator `--check` unchanged
(only `AllowsConfirmation`).
