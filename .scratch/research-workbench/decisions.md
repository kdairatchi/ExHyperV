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
