# 14 — Lab checkpoints (save/restore workflow state)

Status: needs-triage
Type: task
Slice: 1b
Original ID: (new, promoted from design conversation 2026-12-29)
Blocked by: 05, 06
Size: M

## Outcome

Researchers can name a lab state and revert to it. The headline use case:
after spending 10+ minutes on `provision` (install tools, configure
environment, import samples), save a "ready" state so each subsequent
reproduction starts from it instead of reprovisioning. Secondary use:
save per-step checkpoints to replay a specific crash reproduction without
rerunning earlier steps.

This turns the single-lab model into a three-layer picture:

- **Base image** — researcher-supplied VHDX, read-only, immutable.
- **Lab differencing disk** — the current working state, written to
  `labs/<labId>/lab.vhdx` as a child of the base image.
- **Named checkpoints** — Hyper-V VM checkpoints on the lab VM. Each
  checkpoint carries a Research-side record (profile id, step id,
  UTC time, run id, hash of inputs).

## Design

**Primitive.** Hyper-V native checkpoints: `Checkpoint-VM`,
`Restore-VMCheckpoint`, `Remove-VMCheckpoint`, `Get-VMCheckpoint`.
No custom VHDX cloning — the Hyper-V primitive is the contract.

**Checkpoint policy** on the profile (new schema block):

```jsonc
"checkpoints": {
  "enabled": true,                    // off → skip all auto checkpoints
  "autoAfterSetup": true,             // checkpoint after the last provision step
  "autoBeforeRun": false,             // checkpoint right before each run step
  "retainCount": 5,                   // keep the N newest; evict oldest-first
  "namePattern": "<profile>-<stepId>-<utcIso>"
}
```

Defaults when the block is absent (schema v0.1.1 → v0.1.2 migration):
`enabled=true`, `autoAfterSetup=true`, `autoBeforeRun=false`,
`retainCount=5`. Opt-out, not opt-in — the "save your setup" flow is
what makes the workbench worth using twice.

**Research-side checkpoint record** stored alongside the lab:

```jsonc
// labs/<labId>/checkpoints/<checkpointId>.json
{
  "id": "0193a7c2-...-uuidv7",
  "hyperVCheckpointId": "<GUID>",
  "labId": "...",
  "profileId": "windows-binary-triage",
  "resolvedProfileSha256": "...",
  "createdAtUtc": "2026-12-29T...",
  "triggerStep": "s3-provision-tools",
  "kind": "auto-after-setup | manual | auto-before-run"
}
```

**Run manifest extension** (ticket 05 shape): a run records
`startedFromCheckpointId` so evidence bundles are reproducible from a
known state.

**Retention.** When a new checkpoint lands and `retainCount` is
exceeded, delete the oldest **auto** checkpoint first. Never evict a
**manual** checkpoint unless the researcher asks for it. This matches
the "sticky named save, rolling buffer of autos" expectation.

## Files to touch

New under `src/ExHyperV.Core/Research/` (namespace `ExHyperV.Research`):

- `Abstractions/LabCheckpoint.cs` — record
  `(string Id, string LabId, string HyperVCheckpointId, string ProfileId, string ResolvedProfileSha256, DateTime CreatedAtUtc, string? TriggerStep, LabCheckpointKind Kind)`.
- `Abstractions/LabCheckpointKind.cs` — enum
  `AutoAfterSetup | AutoBeforeRun | Manual`.
- `Abstractions/ProfileCheckpointPolicy.cs` — the profile sub-record.
- `Abstractions/ILabCheckpointService.cs` — interface:
  - `Task<ApiResponse<LabCheckpoint>> CreateAsync(labId, kind, triggerStep?, ct)`.
  - `Task<ApiResponse<Unit>> RestoreAsync(labId, checkpointId, ct)`.
  - `Task<ApiResponse<IReadOnlyList<LabCheckpoint>>> ListAsync(labId, ct)`.
  - `Task<ApiResponse<Unit>> DeleteAsync(labId, checkpointId, ct)`.

Extend existing:

- `Profile.cs` — add `Checkpoints` nullable property.
- `ProfileValidator.cs` — add rule
  `profile.checkpoints.retainCount.range` (1..50 default, settable via
  ticket 13 LimitPolicy).
- Schema v0.1.1 (research/profiles/profile.schema.json) adds the block.
- `ProfileMigrations.cs` — 0.1.0 → 0.1.1 migration adds the default
  policy block without failing older profiles.
- `Labs/ResearchLabCheckpointService.cs` — the implementation.
  Wraps the existing `HyperVHostService` or equivalent in
  `ExHyperV.Services`. Logs every op through `CoreDiagnostics.Report`.
- `Preflight/ResearchPreflight.cs` (ticket 04) gains a
  "Hyper-V checkpoint feature available" check.

MCP surface (ticket 10/11):

- `research_lab_checkpoint_create(labId, kind, triggerStep?, description?)`.
- `research_lab_checkpoint_restore(labId, checkpointId)`.
- `research_lab_checkpoint_list(labId)`.
- `research_lab_checkpoint_delete(labId, checkpointId)`.

Hooks into lifecycle:

- After the last `provision`-typed step finishes successfully, the run
  orchestrator calls `CreateAsync(labId, AutoAfterSetup, lastStep.Id)`
  iff `checkpoints.autoAfterSetup` is true.
- Before every `run`-typed step, if `autoBeforeRun` is true,
  `CreateAsync(labId, AutoBeforeRun, step.Id)`.
- On lab destroy (reset), all Research-side checkpoint records are
  cleared along with the Hyper-V checkpoints.

## Tests

- `ProfileCheckpointPolicyValidationTests` — `retainCount` out of range;
  policy block omitted → defaults applied.
- `LabCheckpointServiceIntegrationTests` (behind the existing
  Windows/Hyper-V integration gate) — create, list, restore, delete,
  retention eviction (oldest auto first).
- `ResearchPreflightTests` — the new "checkpoint feature available"
  rule raises a Preference finding on hosts without the capability
  (ticket 13 severity tier).
- Update `BuiltInWindowsBinaryTriage_FailsSentinelValidation` to assert
  that the built-in's default checkpoint block loads without
  introducing a new error class (sentinel still fails, no new noise).

## Settings integration (ticket 13 cross-link)

- `limits.checkpoints.retainCount.min` / `max` (default 1 / 50).
- `paths.checkpoints` → `%LOCALAPPDATA%\ExHyperV\Research\labs\<labId>\checkpoints\`.
- Severity for the new preflight rule starts at Preference.

## Open questions

- **Production vs. Standard checkpoints.** Production (VSS, app-consistent)
  is safer but requires Integration Services in the guest. Standard
  (saved-state) always works. Default to Standard for binary-triage
  profiles (we are often analysing untrusted software and do not want
  to depend on guest cooperation); allow profiles to opt into Production
  for web/API profiles where guest IS is a given. Flag as a profile
  setting: `checkpoints.kind: "standard" | "production"`.
- **Checkpoint tree branching.** Hyper-V allows branched checkpoint
  trees. For v0.1 keep it linear (no branching); revisit if a profile
  needs it.
- **Evidence bundles across checkpoints.** A run that starts from a
  checkpoint should still produce a self-contained evidence bundle;
  the `startedFromCheckpointId` is metadata, not a dependency.

## Notes

- Hyper-V checkpoints are a durable Windows feature — the risk surface
  is small and the researcher UX is huge. This is the "save your 10
  minutes of tool installs" ticket.
- Pair with the tool-catalog work (ticket in the fog) — the natural
  flow becomes: researcher picks a tool pack → provisioning installs
  → auto-checkpoint lands → every future run starts from the pack.
  That's the UniGetUI-style experience, but scoped to one lab.
- **Scope note for whoever picks this up:** do not design on top of
  ticket 05's run manifest until it is merged; `startedFromCheckpointId`
  is a cross-cutting field that should be added inside ticket 05, not
  bolted on from here.
