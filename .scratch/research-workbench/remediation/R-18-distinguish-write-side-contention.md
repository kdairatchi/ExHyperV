# R-18: Distinguish write-side contention from permanent AccessDenied

**Status**: BACKLOG (proposed, not started).
**Priority**: Future improvement — **not** a release blocker.
**Source**: Codex 2026-12-30 R-07 real-semantics follow-up; HANDOFF §13.11.

## Problem

When the manifest is held open by a reader whose `FileShare` grants
Read but not Delete, the service's write path calls
`File.Move(staging, manifest, overwrite: true)`. On Windows,
`MoveFileEx(MOVEFILE_REPLACE_EXISTING)` requires DELETE access on the
destination; the missing Delete share causes
`ERROR_ACCESS_DENIED` (not `ERROR_SHARING_VIOLATION`). .NET surfaces
this as `UnauthorizedAccessException`, which the classifier maps to
`CoreErrorCode.AccessDenied` — identical to a true permission failure.

**Callers cannot distinguish retryable contention from permanent
denial on this path.** Both surface the same way end-to-end.

## Why not fix now

- Fix requires a design decision between:
  1. Pre-move holder probe (open target with retry-in-N-seconds
     semantics to see if the holder releases).
  2. Dedicated `TryPublish` primitive with a distinct result type.
  3. Post-failure heuristic (re-check whether the ACL actually
     permits write to the directory; if yes, downgrade to
     contention).
- Each option has a different public-contract impact. The user
  directive 2026-12-31 preserves diagnostic uncertainty — do NOT
  silently upgrade AccessDenied to FileInUse without evidence.
- Design must be presented before implementation (consistent with
  how R-03 is being handled).

## Why it should still happen eventually

- Under ENOCH federation (multi-process writers), this is a common
  path, and losing the retryability signal there is a real
  availability hit.
- Even single-process callers that spawn child readers
  (e.g. during repair) will hit this.

## Not release-blocking because

- Current behavior is conservative-safe: callers treat all
  AccessDenied as non-retryable, which is wrong in this case but
  not unsafe.
- No corruption or data loss. Just missed retry opportunities.

## Dependencies

- Related to R-05 (preflight gating) in terms of which paths need
  which locking semantics.
- Related to R-19 (cross-process coordination) — a
  single-authoritative-writer architecture makes this moot by
  design.

## Acceptance (for when it's picked up)

- Chosen design implemented behind an internal seam.
- Regression test extending
  `ResearchErrorDiagnosticTests.cs` that exercises a real
  `FileShare.Read`-only holder and demonstrates the new distinction
  (FileInUse for the holder-will-eventually-release case; AccessDenied
  otherwise).
- No public-contract expansion unless the design review requires it.
