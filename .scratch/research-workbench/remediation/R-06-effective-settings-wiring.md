# R-06: Effective-settings wiring reaches production consumers

**Source finding IDs.** Claude #15 (`Program.cs:258`). ORACLE:
**PARTIALLY CONFIRMED** · High · Medium · P1.

**Verified portion.** The settings service and MCP settings tools
**do** load overlays, validate them, and compute effective snapshots
correctly. However, DI in `Program.cs` registers `ResearchSettings` as
singleton = `ResearchSettings.Default`, and `ResearchRunService`,
`ResearchCompletionStore`, `ResearchEvidenceService`,
`ResearchLabService` and the hash adapter are constructed once from
that snapshot. Overlay writes via `research_settings_set_*` persist
to disk but do not reach the long-lived consumers — they keep their
initial defaults for process lifetime.

**Investigation requirement (not fix).** Claude's example of raising
`MaxCheckpointsPerLab` from 8 to 32 via MCP is **unsupported** —
ORACLE notes the MCP toolset currently exposes no limit setter.
Safety and allowed-value overlays **are** reachable, and the wiring
gap is real for those; the ticket's acceptance criteria therefore
bound the fix to the verified path rather than the unverified
example.

**Priority.** P1.

**Dependencies.** None for the wiring; useful before R-04 and R-09
which depend on effective policy. Can start immediately.

**Affected files (planning only — do not edit yet).**
- `src/ExHyperV.Mcp/Program.cs` — DI composition.
- `src/ExHyperV.Core/Research/Settings/ResearchSettingsService.cs` —
  may expose an `IResearchSettingsSnapshot` accessor consumers read
  per operation.
- Consumers: `ResearchLabService`, `ResearchRunService`,
  `ResearchEvidenceService`, `ResearchCompletionStore`,
  `HashMetadataAdapter`, `ProfileResolver`.

**Acceptance criteria.**

- [ ] Each consumer resolves a fresh, validated effective snapshot at
      the start of every operation that enforces a policy (or at
      construction when the operation is short-lived and policy drift
      is immaterial — document which case applies per consumer).
- [ ] An MCP settings write that succeeds is observable by the next
      consumer operation without a process restart, limited to the
      overlays actually supported today (safety, allowed values).
- [ ] Invariant checks already in the settings service (e.g.
      invariant-override rejection) are preserved at the consumer
      boundary; snapshots never bypass them.

**Positive and negative controls.**

- **Positive:** all existing `ResearchSettingsServiceTests` and
  `ResearchSettingsLoaderTests` continue to pass.
- **Negative:** no consumer reads overlay values for *unsupported*
  surfaces (e.g. no sudden limit-setter route added for policy that
  has no setter tool today).

**Regression test requirements (write before implementation).**

1. `SettingsOverlayWrite_ObservedByNextValidation_WithinSameProcess`
   — using production-style DI, write a safety override via the
   settings service, invoke profile validation, observe the overridden
   severity.
2. `SettingsOverlayRemoval_ReenablesGate_WithoutRestart` — remove the
   same override; next validation returns to default severity.
3. `SettingsInvariantOverride_StillRejectedAtConsumerBoundary` —
   negative: overlay carrying an invariant-override must still be
   refused.
4. `SettingsSnapshot_IsImmutable_BetweenOperationBoundaries` —
   mid-operation overlay write does not retroactively change a
   decision already made for that operation.
5. **Negative control:** `SettingsWiring_DoesNotExposeMissingSetterSurface`
   — attempting to flip a limit via a tool that doesn't exist today
   returns the expected tool-missing error; no accidental limit
   setter is added.

**Verification procedure.**

1. Red tests 1–2 fail; 3–5 pass or green trivially.
2. Rewire DI; tests 1–2 go green, 3–5 stay green.
3. No change in the MCP tool surface (no new tools added here).

**Definition of done.**

- Five tests pass.
- Documented note in `.scratch/research-workbench/decisions.md`
  recording the per-operation snapshot pattern.
