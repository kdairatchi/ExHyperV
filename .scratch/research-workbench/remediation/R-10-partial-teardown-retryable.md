# R-10: Partial teardown becomes retryable, not silently terminal

**Source finding IDs.** Claude #9 (`ResearchLabService.cs:207`).
ORACLE: CONFIRMED · High · P1.

**Confirmed root cause.** `DestroyAsync` continues past VM teardown
and disk deletion failures to workspace removal, records the errors
in `StateReason`, then unconditionally writes `LabState.Destroyed`.
A later retry short-circuits the "already destroyed" guard and
never re-invokes the backend. A real Hyper-V VM / VHDX can be left
registered while the manifest claims the lab is destroyed. The
`DefaultLabHyperVBackend.DestroyVmAsync` helper also collapses every
non-Unregistered result into one generic `deleteFailed` kind,
feeding this ambiguity.

**Priority.** P1.

**Dependencies.** R-01 (canonical lab identity), R-07 (atomic
persistence of the new retryable state), R-09 (per-lab lock).

**Affected files (planning only — do not edit yet).**
- `src/ExHyperV.Core/Research/Labs/ResearchLabService.cs` —
  `DestroyAsync` state machine.
- `src/ExHyperV.Core/Research/Labs/DefaultLabHyperVBackend.cs` —
  split retryable vs terminal destroy results.
- `src/ExHyperV.Core/Research/Abstractions/Lab.cs` — add a
  `DestroyFailed` (or similarly named) non-terminal state.

**Acceptance criteria.**

- [ ] On any partial teardown failure, the manifest persists in a
      non-terminal retryable state that still exposes an ownership
      record. The existing `StateReason` field keeps its diagnostic
      content.
- [ ] Re-calling `DestroyAsync` on that retryable state re-enters
      the full destroy logic (instead of short-circuiting as
      "already destroyed") and picks up the remaining work.
- [ ] `DestroyVmAsync`'s result kind distinguishes
      Registered / InvalidState (retryable) from OperationFailed
      (terminal cleanup failure that still permits retry via
      operator intervention).
- [ ] A fully successful first-pass destroy still writes `Destroyed`
      and remains idempotent on repeat.

**Positive and negative controls.**

- **Positive:** existing destroy happy-path and terminal-idempotence
  tests keep passing.
- **Negative:** retry after full success is still a no-op.

**Regression test requirements (write before implementation).**

1. `Destroy_WhenBackendDestroyVmFails_StaysRetryable` — inject VM
   teardown failure; first response reports incomplete cleanup; lab
   state is retryable, not `Destroyed`.
2. `Destroy_WhenDiskDeleteFails_StaysRetryable` — disk cleanup
   failure.
3. `Destroy_WhenWorkspaceRemovalFails_StaysRetryable` — workspace
   `Directory.Delete` failure.
4. `Destroy_Retry_AfterFirstPartial_InvokesBackendAgainAndFinishes`
   — second call reruns outstanding steps; final state becomes
   `Destroyed`.
5. `Destroy_Retry_AfterFullSuccess_IsIdempotent` — negative control.
6. **Backend split control:** `DestroyVmAsync_Kinds_AreRetryableVsTerminal`
   — direct backend test asserts both result kinds.

**Verification procedure.**

1. Red tests 1–4 fail on current head.
2. Introduce retryable state + backend split; all go green; existing
   tests remain green.
3. Full Core suite totals unchanged.

**Definition of done.**

- Six tests pass.
- New `LabState.DestroyFailed` (name TBD in review) is a registered
  diagnostic label if it reaches the diagnostic sink.
- Reset ticket (`.scratch/.../issues/07-lab-reset.md`) referenced in
  the new state's inline comment so later readers find the
  requirement.
