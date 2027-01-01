# R-08: Per-run read-check-write transaction

**Source finding IDs.** Claude #13 (`ResearchRunService.cs:245`).
ORACLE: CONFIRMED · High · Medium · P1.

**Confirmed root cause.** `TransformAsync` is read-modify-write with
no per-run serialization. Distinct MCP acknowledgement, start,
cancel and execute calls can overlap on one run; two callers read
the same stale manifest, both transform, the second write wins, and
the first caller's change is silently dropped.

**Not promoted.** Claude's claim that this race lets Start accept a
missing required acknowledgement is **not established** — Start
still checks acknowledgements in the snapshot it reads. The ticket
addresses the verified lost-update defect only.

**Status.** REVIEW. The implementation and 32 focused Core tests are
green. Independent spec review found the timeout acceptance criterion
requires `TransientFailure`, while the implementation uses the existing
`OperationFailed` kind with a dedicated diagnostic and the repository's
`ApiErrorKind` does not define `TransientFailure`. Align the criterion
with the supported result contract or change the result contract, then
independently re-review. The transaction covers existing-run mutations
in one process and its timeout is configurable at construction.

**Priority.** P1.

**Dependencies.** R-01 (canonical run ID = lock key), R-07 (atomic
publication under transaction). Needed for R-11 (completion write-
once) and R-12 (cancellation terminal state).

**Affected files (planning only — do not edit yet).**
- `src/ExHyperV.Core/Research/Runs/ResearchRunService.cs` — add a
  per-run `SemaphoreSlim`-keyed transaction wrapper around
  `GetAsync + transform + WriteAsync`.

**Acceptance criteria.**

- [ ] All mutating run operations (`AddConfirmationAsync`,
      `AcknowledgeWarningAsync`, `StartAsync`, `CancelAsync`,
      `ErrorAsync`, `CompleteAsync`, `RecordStepAsync`) are wrapped
      in a `WithRunLockAsync(resolvedRunId, …)` helper that holds the
      per-run semaphore for the full read-check-write cycle.
- [ ] Lock key is the canonical run ID from R-01; non-canonical ids
      never reach the lock.
- [ ] Timeouts bound to a configurable value (default 30s); timeout
      returns `TransientFailure`.
- [ ] No lock leak on exception paths (verified by test).

**Positive and negative controls.**

- **Positive:** existing sequential tests (`Plan`,
  `AddConfirmation_IsIdempotent`, `Start_SucceedsWhenAllRequiredConfirmationsAcked`)
  continue to pass.
- **Negative:** when a non-mutating operation (`GetAsync`) is called
  concurrently with a mutation, it either returns the pre-mutation
  snapshot or the post-mutation snapshot — never a torn mix.

**Regression test requirements (write before implementation).**

1. `TwoConcurrentAddConfirmation_BothPersist` — two distinct
   confirmation records; after the race both appear in the final
   manifest (positive serialisation test).
2. `StartAndCancel_Overlap_OrderingIsOneValidSequence` — assert the
   final state is either `Running` (then a second `CancelAsync` can
   legitimately move it to `Cancelled`) or `Cancelled` straight
   away, but never a torn mix.
3. `Ack_And_RecordStep_Overlap_NoLostUpdate` — assert both show in
   final manifest.
4. **Negative control:** `MissingRequiredAck_StillBlocksStart` —
   the ack gate is not weakened; a start with no ack still fails,
   confirming the race fix did not open the gate.
5. `Lock_IsNotLeaked_OnException` — force `WriteAsync` to throw
   inside the transaction; a follow-up operation on the same run id
   acquires the lock within the timeout.

**Verification procedure.**

1. Red tests 1–3 fail under current head.
2. Add the per-run transaction; all go green.
3. Full Core suite totals unchanged.

**Definition of done.**

- Five tests pass.
- `ResearchRunService` no longer exposes an unsynchronised
  read-modify-write path.
- Lock lifetime documented inline.
