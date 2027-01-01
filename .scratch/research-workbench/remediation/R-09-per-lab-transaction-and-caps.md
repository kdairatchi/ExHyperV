# R-09: Per-lab transaction and checkpoint-cap reservation

**Source finding IDs.** Claude #11 (`ResearchLabService.cs:283`).
ORACLE: CONFIRMED · High · Medium · P1.

**Confirmed root cause.** `CreateCheckpointAsync` enforces
`MaxCheckpointsPerLab` with list-then-create and no lock, so two
concurrent MCP callers both see `count < cap` and both proceed. The
name-conflict check races the same way. The identical
read/check/act/write shape on `CreateAsync`, `StartAsync`,
`StopAsync`, `DestroyAsync`, `RestoreAsync` lets state transitions
interleave.

**Priority.** P1.

**Dependencies.** R-01 (canonical lab ID = lock key), R-07 (atomic
persistence inside the transaction), R-06 (effective cap value).

**Affected files (planning only — do not edit yet).**
- `src/ExHyperV.Core/Research/Labs/ResearchLabService.cs` — add
  `WithLabLockAsync(resolvedLabId, …)` wrapper and migrate every
  mutating method.

**Acceptance criteria.**

- [ ] All mutating lab operations hold a per-lab semaphore across the
      full read + policy-check + backend-call + write cycle.
- [ ] Checkpoint cap is re-read inside the lock immediately before the
      backend call; a concurrent caller that drove the count to `cap`
      first makes the second caller refuse with
      `lab.checkpoint.capReached`.
- [ ] Name-conflict check is inside the lock; duplicate-named
      checkpoints cannot slip in by racing.
- [ ] State-transition guards (`Provisioned → Running`, etc.) re-read
      state inside the lock.
- [ ] Timeout behaves like R-08's run lock.

**Positive and negative controls.**

- **Positive:** existing `ResearchLabServiceTests` sequential cap and
  duplicate-name tests keep passing.
- **Negative:** concurrent caller admitted *past* the lock still
  cannot bypass the cap — it must refuse.

**Regression test requirements (write before implementation).**

1. `TwoCreateCheckpoint_AtCapMinusOne_OnlyOneSucceeds` — N parallel
   calls at `count == cap - 1`; exactly one succeeds.
2. `TwoCreateCheckpoint_SameName_OnlyOneSucceeds` — same-name
   contention; one succeeds, the other returns
   `lab.checkpoint.nameConflict`.
3. `StartAndDestroy_Overlap_OneWins_OtherRejectedByWrongState` —
   state transitions linearise.
4. **Negative control:** `SingleThreadedCapCase_StillRefuses` —
   sequential `count == cap`; existing behaviour retained.
5. `LabLock_NotLeaked_OnBackendFailure` — simulate backend throw;
   next operation on the lab acquires the lock within timeout.

**Verification procedure.**

1. Red tests 1–3 fail against current head (demonstrating the race).
2. Add the per-lab transaction; all go green.
3. Full Core suite totals unchanged.

**Definition of done.**

- Five tests pass.
- Effective cap comes from the snapshot wired in R-06.
- No MCP tool surface change.
