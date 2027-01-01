# R-13: Lab restore reconciles observed VM state

**Source finding IDs.** Claude #12 (`ResearchLabService.cs:338`).
ORACLE: **PARTIALLY CONFIRMED** · Medium · P2.

**Verified portion.** `RestoreCheckpointAsync` updates checkpoint
id and timestamp on success but never queries the VM's post-restore
power state. Standard and Production snapshots behave differently
(captured vs reset power state), and Core's restore path has an
"applied / restart failed" outcome that can leave the VM in a
state the manifest does not reflect. Later lifecycle gates
(`StartAsync` refusing because manifest still says Running,
`StopAsync` calling backend on an already-off VM) then diverge
from reality.

**Investigation requirement (not fix).** Claude's example
(a successful production restore leaves a previously Running VM
Off) **overlooks** the normal Core restart path, which restarts a
VM that was running/paused before restore. The ticket therefore
scopes acceptance criteria to "reconcile the observed post-restore
state" rather than to Claude's specific scenario, and files an
investigation task to enumerate the real divergence paths.

**Priority.** P2.

**Dependencies.** R-09 (per-lab transaction so the reconciliation
is atomic with restore) and R-07 (atomic persistence).

**Affected files (planning only — do not edit yet).**
- `src/ExHyperV.Core/Research/Labs/ResearchLabService.cs` —
  `RestoreCheckpointAsync`.
- `src/ExHyperV.Core/Research/Labs/DefaultLabHyperVBackend.cs` —
  expose a `QueryPowerStateAsync` (if not already) or return the
  observed state from `RestoreAsync`.

**Acceptance criteria.**

- [ ] After a successful backend restore, `ResearchLabService`
      queries (or receives) the observed VM power state and
      reconciles `Lab.State` within the per-lab transaction.
- [ ] A restore that reports "applied / restart failed" leaves the
      manifest in a state that reflects that outcome and is
      specifically distinguishable (`Lab.StateReason` or a new
      sub-state).
- [ ] An unknown or unreadable post-restore state produces
      `lab.restore.observedStateUnknown` and refuses to replay
      without an explicit re-observation step.
- [ ] Forcing every restore to `Stopped` is explicitly **not** done
      — successful restarts stay `Running`.

**Positive and negative controls.**

- **Positive:** `ResearchLabServiceTests` restore test retains its
  checkpoint-id and timestamp assertions and adds a reconciled
  state assertion.
- **Negative:** restore that fails before applying still returns
  without updating the record.

**Regression test requirements (write before implementation).**

1. `Restore_PostApplied_ObservedRunning_ReconcilesRunning` — backend
   fixture observes `Running` → manifest stays `Running`.
2. `Restore_PostApplied_ObservedOff_ReconcilesStopped` — fixture
   observes `Off` → manifest becomes `Stopped`.
3. `Restore_AppliedThenRestartFailed_RecordsDistinguishableState`
   — fixture reports restart failure after apply; manifest state
   indicates the hybrid outcome.
4. `Restore_UnknownObservedState_RefusesReplay` — fixture returns
   unknown; manifest records `observedStateUnknown` and the next
   `StartAsync`/`StopAsync` requires explicit re-observe.
5. **Negative control:** `Restore_BackendError_ReturnsWithoutManifestChange`
   — existing behaviour preserved.
6. **Investigation task** (does not gate R-13): enumerate every
   Core restore outcome (skip-restart, restart-success, restart-
   failure, state-read failure) and map each to a reconciled
   manifest state. Record under
   `.scratch/research-workbench/investigations/restore-outcomes.md`.

**Verification procedure.**

1. Red tests 1–4 fail on head.
2. Add reconciliation under the per-lab transaction; tests pass.
3. Full Core suite totals unchanged.

**Definition of done.**

- Five tests pass; investigation note filed with explicit outcome
  table.
