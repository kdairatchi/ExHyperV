# R-07 acceptance-criteria reconciliation

**Ticket**: R-07 — Atomic manifest publication for runs and labs.
**Status**: REVIEW (preserved by user decision 2026-12-30).
**Scope**: reconcile the spec's error-kind requirement with the
implementation's actual error kind.

## Spec line, verbatim

From R-07-atomic-manifest-write.md, acceptance #2:

> surfaces a specific error with `ApiErrorKind.Internal` or
> `TransientFailure`.

## Implementation lines, verbatim

- `src/ExHyperV.Core/Research/Runs/ResearchRunService.cs:381-388` —
  surfaces `OperationFailed` for `AtomicResearchManifest` write
  failures (also `AccessDenied` for the Windows-locked-file class).
- `src/ExHyperV.Core/Research/Runs/AtomicResearchManifest.cs` —
  underlying writer uses the same error kinds.

## The gap

Spec requires one of two specific `ApiErrorKind` values. The
implementation returns a third kind. The `ApiErrorKind` enum does
not contain `Internal` or `TransientFailure` at the version the
spec was authored against — the spec cites error kinds that do not
exist in the current enum.

This is primarily a **spec vocabulary** problem: the spec borrowed a
category name from the surrounding research posture; the actual API
error enum uses `OperationFailed`, `AccessDenied`, and the finer
`InvalidArgument` / `NotFound` family.

## Why the current error kind matters

Callers (notably ENOCH, once federation begins) make **retry**
decisions on the basis of the error kind. The semantic distinction
the spec was pointing at is:

- Permanent failure (do not retry) ↔ `OperationFailed`.
- Transient failure (safe to retry after a short backoff) ↔ what the
  spec called `TransientFailure`.

Both of R-07's actual failure modes — the Windows replacement race
and the AccessDenied during rename — are **transient** in principle:
retrying after a short interval would likely succeed. Surfacing them
as `OperationFailed` loses the retry hint.

## Acceptance criterion that R-07 must pass before leaving REVIEW

Three authorship options (choice **not committed** here):

1. **Add `TransientFailure` to `ApiErrorKind`** and remap the
   AtomicResearchManifest contention path to it. Lowest risk; adds
   one enum value. Requires checking downstream `switch` sites and
   extending the catalog classification for the new value.
2. **Keep `OperationFailed`** and add a sub-code
   (`run.manifest.contention`) that callers can key off for retry.
   Zero API-surface change; requires downstream clients to key off
   the sub-code string.
3. **Amend the spec** to say `OperationFailed` with sub-code
   `run.manifest.contention`. Lowest implementation cost; locks in
   the current behaviour.

**Recommended path**: option 1, because it gives ENOCH a clean,
machine-readable retry signal, which is exactly the integration
surface decision #6 (shared evidence contract) is about to ask of
the error family.

## Verification tests that must pass before REVIEW → VERIFIED

Regardless of path chosen:

- `AtomicResearchManifest` race → caller sees the agreed error
  kind.
- Caller-replay of the failed write → succeeds on the second
  attempt.
- No partial manifest visible to a concurrent reader at any point
  during the failure path.

## Status gate

R-07 remains in REVIEW until a reconciliation path is chosen, the
enum/catalog/test changes land, and an independent reviewer signs
off. The reviewer should **not** be the spec-axis sub-agent that
originally flagged the mismatch.

## 2026-12-30 Codex follow-up — real Windows semantics

Codex pushed back on the original synthetic-HResult tests. Real
Windows semantics mapped by holding `run.json` open through a real
`FileStream`:

- `FileShare.None` holder: service's read fails with
  ERROR_SHARING_VIOLATION → classifier → **DiagnosticCode = FileInUse**
  even though ErrorKind stays AccessDenied and the textual sub-code
  stays `run.manifest.accessDenied`.
- `FileShare.Read` holder: service's write (`File.Move(overwrite)`)
  fails with ERROR_ACCESS_DENIED (because MoveFileEx needs DELETE
  share) → UnauthorizedAccessException → **DiagnosticCode =
  AccessDenied**. Real contention is diagnostically
  indistinguishable from permanent permission denial in this case.

Documented in HANDOFF §13.11 as a known limitation. Three
follow-up tickets implied, not yet filed:

1. Reshape `ErrorKind` and the textual sub-code on the read-side
   contention path to agree with `DiagnosticCode = FileInUse`
   (a public contract change — requires catalog + fingerprint
   update, blocked by the contract fingerprint resign + catalog
   classification work, currently unticketed; shared hard dependency
   with R-16. Not blocked by R-06, which is a separate
   effective-settings-wiring ticket).
2. Distinguish write-side contention from permanent AccessDenied
   via either (a) a pre-move holder probe, (b) a dedicated
   `TryPublish` primitive, or (c) a post-failure re-attempt that
   classifies by how many attempts land successfully.
3. ENOCH federation: the current `ResearchRunTransaction` is
   process-local (`SemaphoreSlim`-table). Cross-process
   coordination requires a filesystem lock file, named mutex, or
   sqlite journal. Scope decision deferred to the ENOCH umbrella
   architecture.

R-07's status does **not** change from this follow-up. The
`DiagnosticCode` channel delivers correct retryability signal on
the primary contention path; the remaining shortfalls are
tracked as explicit known limitations with verifiable regression
tests in place (`ResearchErrorDiagnosticTests.cs`).

**Diagnostic uncertainty posture (user directive 2026-12-31)**:
ambiguous access-denied failures (write-side path, FileShare.Read
holder) MUST NOT be upgraded to `FileInUse`. The honest
classification for an unobservable cause is `AccessDenied`, even
when the holder is actually a cooperating reader. Callers that
want to distinguish contention from permanent denial need an
additional probe (which does not exist today and is not in
scope for R-07). Any future work on this branch must preserve the
uncertainty: a non-contention-provable AccessDenied stays
AccessDenied, never silently relabelled.

Tests that exercise this directive:

- `RunWrite_RealHeldManifest_FileShareRead_DiagnosticCodeIsAccessDenied`
  pins `DiagnosticCode = AccessDenied` for the write-side case,
  explicitly refusing to relabel it as contention.
- `RunWrite_PermissionFailure_StaysAccessDenied` confirms a real
  `UnauthorizedAccessException` is classified identically — i.e.
  the ambiguity is honest, not hidden.

Tests added:

- `RunWrite_RealHeldManifest_FileShareNone_DiagnosticCodeIsFileInUse`
- `RunWrite_RealHeldManifest_FileShareRead_DiagnosticCodeIsAccessDenied`
- `RunWrite_RealHeldManifest_RetryAfterReleaseSucceeds`

All green. Consolidated Codex review package updated accordingly.
