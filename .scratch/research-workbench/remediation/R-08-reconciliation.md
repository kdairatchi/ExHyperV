# R-08 acceptance-criteria reconciliation

**Ticket**: R-08 — Per-run read-check-write transaction.
**Status**: REVIEW (preserved by user decision 2026-12-30).
**Scope**: reconcile the spec's timeout error kind with the
implementation's actual error kind. Same family of gap as R-07.

## Spec line, verbatim

From R-08-per-run-transaction.md, acceptance #3:

> timeout returns `TransientFailure`.

## Implementation lines, verbatim

- `src/ExHyperV.Core/Research/Runs/ResearchRunService.cs:354` —
  returns `OperationFailed` with diagnostic code
  `run.transaction.timeout`.
- Mirrored in `ResearchEvidenceService.cs:62` (`FinalizeAsync`
  acquire path) and `ResearchCompletionStore.cs:52` (`SaveAsync`
  acquire path).

## The gap

Same as R-07: the spec names `TransientFailure` as the kind; the
`ApiErrorKind` enum does not have that member. The diagnostic
sub-code `run.transaction.timeout` carries the retryability hint
already, but the top-level error kind is still `OperationFailed`.

## The transaction-timeout case is unambiguously transient

Unlike manifest contention, which can be a sign of either a race or
a stuck lock, a transaction timeout is **definitionally transient**:
the lock was held by another caller who has either released it by
now or will release it eventually. A caller can retry; the retry's
outcome is a function of time, not of state.

This gives the "add `TransientFailure` to the enum" option #1
(from R-07's reconciliation note) more weight — the transaction
timeout is the clearer motivating case.

## Acceptance criterion that R-08 must pass before leaving REVIEW

Same three options as R-07; the recommended path is the same:

**Option 1 (recommended)**: add `TransientFailure` to `ApiErrorKind`,
remap `run.transaction.timeout` to it, add `catalog.json` entries
for the new enum value, update tests.

If this option is chosen, R-07 and R-08 should ideally **land
together** in one commit so the enum change ships once rather than
twice.

## Cross-cutting with R-16

R-16 (the dedicated-MCP policy gate) is also going to add catalog
entries. Sequencing:

- Fingerprint resign + catalog classification must be VERIFIED first
  (user decision #2: no `Contracts.sha256` update until final
  generated contract + independent security review).
- Then R-07 + R-08 land together, adding `TransientFailure` to the
  classified catalog.
- Then R-16, consuming the stable catalog as its gate reference.

## Verification tests that must pass before REVIEW → VERIFIED

- Overlapping acquires → exactly one wins, loser surfaces the agreed
  error kind with `run.transaction.timeout` sub-code.
- Loser retries after lease release → acquires cleanly.
- No partial state leaks through the losing attempt.

The existing regression suite already covers these at
`ResearchRunServiceTests`, `ResearchEvidenceServiceTests`, and
`ResearchCompletionStoreTests`; only the asserted error kind needs
updating when the enum lands.

## Status gate

R-08 remains in REVIEW until R-07 and R-08 are jointly resolved via
the agreed error-kind path, tests reflect the new value, and an
independent reviewer signs off.

## 2026-12-30 Codex follow-up — scope correction

Codex noted that the original R-08 framing conflated two very
different contention scopes. Correction:

**Scope of `ResearchRunTransaction`**: strictly **process-local**.
`src/ExHyperV.Core/Research/Runs/ResearchRunTransaction.cs:14-16`
shows a static `Dictionary<string, Entry>` of `SemaphoreSlim` keyed
by canonical owned-directory path. Two instances of the Core service
running in the same process share the dictionary and coordinate
correctly; two separate processes targeting the same evidence root
coordinate only via OS filesystem sharing rules, not via this
primitive.

**What the timeout tests actually prove**: the DiagnosticCode
`OperationTimedOut` fires when one call to `TransformAsync` /
`FinalizeAsync` / `SaveAsync` on the same service instance times
out waiting for the in-process semaphore. They do NOT exercise
cross-process coordination — nothing in the current tree does, and
no production code path offers cross-process locking.

**Cancellation surface** *(superseded 2026-12-31 — see "Cancellation
contract" section below)*: the original 2026-12-30 framing accepted
either a `Fail(Cancelled)` envelope with `DiagnosticCode =
OperationCancelled`, OR an `OperationCanceledException` propagation.
The user's 2026-12-31 directive replaced that "either outcome"
framing with a single intended contract — a thrown
`OperationCanceledException` — now pinned by the renamed test
`RunTransaction_PreCancelledToken_PropagatesOperationCanceledException`.
The historical "either outcome" wording is retained in this
paragraph only for review context.

**Future ENOCH federation**: ENOCH's broker + per-provider runtime
means multiple processes concurrently touching the same evidence
root is a real scenario. The current `ResearchRunTransaction` offers
zero guarantees there. Required follow-up is an architectural
decision (ADR + separate ticket), not a drop-in change to this
primitive:

- Option A: filesystem lock file (`.lock` file with
  `FileShare.None` hold for the duration of the transaction).
- Option B: named mutex.
- Option C: external coordination layer (sqlite journal, broker).

The decision is deferred to the ENOCH umbrella architecture work;
R-08 remediation does NOT absorb the cross-process concern.

R-08's status does **not** change from this follow-up. The existing
scope (process-local timeout classification) is correct and the
tests pin that behavior; the cross-process gap is explicitly out of
scope and flagged for ADR.

### Cancellation contract (user directive 2026-12-31)

Cancellation surfaces as a **thrown `OperationCanceledException`**,
not as a `Fail(Cancelled)` envelope. This is the single intended
contract, consistent with .NET's `CancellationToken` convention
and with the fact that `ResearchRunService`'s catch blocks do not
include `OperationCanceledException` in their filters. A caller
passing a pre-cancelled token observes an exception; the persisted
run state is unchanged.

Pinned by
`RunTransaction_PreCancelledToken_PropagatesOperationCanceledException`
which asserts exact exception type and verifies state preservation.

The earlier "either outcome accepted" wording has been replaced:
there is one contract, and the test is strict on it.

### Process-local transaction guarantees (restated for clarity)

Within one process, concurrent `AddConfirmationAsync` /
`FinalizeAsync` / `SaveAsync` calls on the same canonical owned
directory are strictly serialized via a shared `SemaphoreSlim`.
Timeout, cancellation, and preservation guarantees apply only
within that scope.

Between two processes (today's App ↔ MCP, tomorrow's ENOCH
federation), no in-memory primitive mediates. Mutual exclusion
falls back to OS-level filesystem sharing semantics (see R-07
real-semantics matrix). Disparate processes may observe one of:

- A `FileInUse` DiagnosticCode (if the losing writer's read step
  hits ERROR_SHARING_VIOLATION).
- An `AccessDenied` DiagnosticCode (if the losing writer's
  `File.Move` hits ERROR_ACCESS_DENIED; diagnostically
  indistinguishable from permanent denial).
- No conflict detection at all, if the two writers happen to
  interleave such that neither's open sees a conflict (unlikely
  under FileShare.None reads, but possible).

### Future ENOCH federation — recommended architecture

User directive 2026-12-31: "consider a single authoritative writer
architecture for future ENOCH federation."

**Recommended path**: single-authoritative-writer per owned
evidence root. One process (the Research broker, or a dedicated
writer agent) holds write authority; other processes submit
transitions via IPC and observe results through read-only
materialisations. This closes the cross-process gap by
construction without needing cross-process locks.

Rationale:

- Lock files are fragile across process crash + stale-lock
  recovery.
- Named mutexes have abandoned-owner semantics that are
  surprisingly leaky under Windows.
- SQLite journal is a heavier dependency for a problem that
  degenerates into "one writer vs many readers".
- Single-authoritative-writer matches ENOCH's broker-centric
  posture; the evidence contract ADR (0003, Proposed) can
  anchor the writer identity.

This is a recommendation for ENOCH-side ADR work, not an R-08
implementation task. R-08 remains scoped to process-local
guarantees.
