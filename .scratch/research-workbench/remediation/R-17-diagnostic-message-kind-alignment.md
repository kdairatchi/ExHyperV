# R-17: Diagnostic message + ErrorKind alignment on manifest contention

**Status**: BACKLOG (proposed, not started).
**Priority**: Future improvement — **not** a release blocker.
**Source**: Codex 2026-12-30 R-07 real-semantics follow-up; HANDOFF §13.11.

## Problem

The manifest-read catch block in `ResearchRunService.GetAsync` reports
`ApiErrorKind.AccessDenied` + `run.manifest.accessDenied: …` even when
the attached `IOException`'s HResult is 0x80070020 (sharing violation)
and `CoreErrorClassifier` has already promoted the `DiagnosticCode` to
`FileInUse`.

Result: `Error`, `ErrorKind`, and `DiagnosticCode` disagree. A caller
keying off `ErrorKind` thinks the failure is permanent; a caller keying
off `DiagnosticCode` correctly sees retryable contention. Both fields
are public contract — the disagreement is a documentation defect
visible to any integrator.

## Why not fix now

- `ErrorKind` and `Error` message strings are catalog-tracked public
  contract. Changing them means regenerating `catalog.json` and
  resigning `Contracts.sha256`.
- The contract fingerprint resign + catalog classification work is
  currently unticketed in the R-01…R-19 set; it is referenced as the
  hard dependency of R-16 and as the drift signal captured in
  HANDOFF §13.9. **Note**: R-06 is a *different* ticket
  (effective-settings wiring) and does NOT cover catalog or
  fingerprint work — any earlier wording to that effect was wrong.
- `DiagnosticCode` already carries the authoritative retryability
  signal, so correctness is preserved; this is a consistency fix,
  not a safety fix.

## Why it should still happen eventually

- Integrator confusion is real. The message literally contradicts the
  structured diagnostic code.
- ENOCH's broker will key off the retryability signal; mismatched
  text in logs/traces complicates triage.

## Not release-blocking because

- Authoritative `DiagnosticCode` is correct today.
- Written specification (R-07) is satisfied at the structured layer.
- Fix can land alongside the next scheduled contract fingerprint
  resign + catalog classification pass with no new surface
  investigation.

## Dependencies

- Blocked by the contract fingerprint resign + catalog
  classification work (currently unticketed; shared hard dependency
  with R-16). Not blocked by R-06, which is a separate
  effective-settings-wiring ticket.
- Natural companion to the same catalog-regeneration pass that
  R-16 consumes.

## Acceptance (for when it's picked up)

- `ErrorKind` matches `DiagnosticCode` semantic on the read-side
  contention path: when `DiagnosticCode = FileInUse`, `ErrorKind`
  should be `OperationFailed` (not `AccessDenied`).
- Textual sub-code renamed from `run.manifest.accessDenied` to
  `run.manifest.inUse` (or equivalent) on the contention branch.
- Catalog + `Contracts.sha256` resign done alongside the next
  contract fingerprint resign pass (shared with R-16 scheduling).
- Regression tests in `ResearchErrorDiagnosticTests.cs` tightened
  from "DiagnosticCode is FileInUse while ErrorKind is AccessDenied"
  to "both agree on contention".
