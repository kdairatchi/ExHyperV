# 07 — LabService.ResetAsync with confirmation token (T6)

Status: ready-for-agent
Type: task
Slice: 1b
Original ID: T6
Blocked by: 06
Size: S

## Outcome

Destroy the lab VM, its workspace, its dedicated switch (if we created
it), and remove the run's working directory. Require a confirmation token
derived from `labPlan.Sha256`; reject stale tokens. Idempotent: second
call returns `Outcome.Succeeded` with `Status = AlreadyReset`.

## Files to touch

Extend `src/ExHyperV.Core/Research/Labs/ResearchLabService.cs`.

Compose from:

- `Management/VirtualMachines/Instances/Deletion/*`
- `Management/VirtualMachines/Instances/VmCreationDirectory` (for workspace
  cleanup)

Tests at `src/ExHyperV.Core.Tests/Research/Labs/`:

- `ResearchLabServiceResetTests.cs` — confirmation required; stale token
  rejected; idempotent second call; dedicated switch removed only if we
  created it.

## Test expectations

- Default is **not** `Force = true` on VM deletion. We call stop → delete
  in two steps so a running VM errors loudly rather than being yanked.
- Workspace removal only touches paths under
  `%LOCALAPPDATA%\ExHyperV\Research\labs\<labId>\`. No wildcards.

## Notes

- Evidence bundles are **not** deleted by reset. They live under a sibling
  path (`evidence\<runId>\`) and survive lab destruction.
