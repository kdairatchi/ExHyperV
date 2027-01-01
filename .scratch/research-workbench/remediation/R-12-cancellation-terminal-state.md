# R-12: Cancellation records a terminal state with completion

**Source finding IDs.** Claude #10 (`ResearchAdapterRunner.cs:171`).
ORACLE: **PARTIALLY CONFIRMED** · High · Medium · P1.

**Verified portion.** `OperationCanceledException` raised inside
`ExecuteCoreAsync`'s step loop (or cleanup) escapes before the
terminal transition and the completion-store save. The outer
`finally` releases the execution claim, but the run is left in
`RunState.Running` with no `FinishedAtUtc` and no completion row.
Finalization is blocked for runs that are still `Running` or that
have no persisted completion.

**Investigation requirement (not fix).** Claude's claim that the
run is "permanently refused" is **contradicted** by the runner,
which explicitly accepts `Running` on re-entry. The verified defect
is about recording the cancellation terminal state and a
persistable completion, not about an unrecoverable lockout. The
ticket therefore scopes acceptance criteria to the verified
observation and keeps the existing re-entry behaviour.

**Status.** VERIFIED after independent review and 63 focused Core passes. The recovery cleanup deadline defaults to 30 seconds. An adapter that ignores cancellation can continue after the runner records its timeout.

**Priority.** P1.

**Dependencies.** R-08 (per-run transaction so the terminal
transition is atomic with the running state read), R-11 (write-
once completion). R-01 for identity.

**Affected files (planning only — do not edit yet).**
- `src/ExHyperV.Core/Research/Runs/ResearchAdapterRunner.cs` —
  cancellation branch in `ExecuteCoreAsync`.
- Possibly a small helper that composes
  `runService.CancelAsync + completionStore.SaveAsync(cancelled)`
  under the per-run transaction.

**Acceptance criteria.**

- [ ] `OperationCanceledException` inside the step loop or
      cleanup is caught; the run transitions to `Cancelled` with
      `FinishedAtUtc`; a `ResearchRunCompletion` with the cancelled
      state is persisted via `IResearchCompletionStore`; the
      exception is rethrown so callers still see cancellation.
- [ ] Cleanup phase runs for all adapters that observed the
      cancelled step so no half-state leaks.
- [ ] Execution claim release remains in `finally` as today.
- [ ] A cancellation token that is independent of the request token
      governs cleanup (so cancelling the request does not kill the
      cleanup needed to record the terminal state). Cleanup is
      bounded by a configurable cleanup-budget timeout; a timeout
      is recorded in the completion.

**Positive and negative controls.**

- **Positive:** `Execute_CancellationBetweenSteps_PropagatesOperationCanceled`
  keeps its exception-propagation assertion; add assertions for
  terminal state + completion.
- **Negative:** cancellation **before** `StartAsync` already does not
  touch the run; that path must not now write a spurious cancelled
  completion.

**Regression test requirements (write before implementation).**

1. `Cancellation_MidStep_RecordsCancelled_And_PersistsCompletion`
   — cancel token mid-adapter; assert `Run.State == Cancelled`,
   `FinishedAtUtc != null`, completion row present with cancelled
   outcome, `OperationCanceledException` observable at caller.
2. `Cancellation_MidCleanup_StillRecordsCancelled` — cancel during
   the cleanup phase.
3. `Cancellation_BeforeStart_DoesNotWriteCompletion` — negative
   control for pre-start cancellation.
4. `ReExecute_AfterCancellation_IsRejected_ReferencingCancelled` —
   terminal-state guard refuses with a message naming `Cancelled`
   (not "stuck Running").
5. `CleanupBudget_Timeout_RecordsCancelledWithTimeoutIndicator` —
   cleanup exceeds the configured budget; completion still written.

**Verification procedure.**

1. Red tests 1–4 fail against head (either exception escapes or
   state stays Running).
2. Add cancellation catch + persisted completion; all go green.
3. Finalization gates remain in place (completion required before
   finalize, running state refused).
4. Full Core suite totals unchanged.

**Definition of done.**

- Five tests pass.
- Cleanup-budget default documented.
