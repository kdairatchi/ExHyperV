# R-07: Atomic manifest publication for runs and labs

**Source finding IDs.** Claude #14 (`ResearchRunService.cs:260` and
`ResearchLabService.cs:374`). ORACLE: CONFIRMED · High · P1. ORACLE
consolidates the two sinks under one ticket.

**Confirmed root cause.** Both `ResearchRunService.WriteAsync` and
`ResearchLabService.WriteAsync` serialize JSON directly over
`File.Create(manifestPath)`, which truncates the existing file in
place. Any mid-write failure — `OperationCanceledException`,
`JsonException`, `UnauthorizedAccessException` from AV, disk full,
process kill — leaves `run.json` / `lab.json` truncated. Subsequent
`GetAsync` returns `*.manifest.malformed` and the record is
unreadable, unresumable, and undeletable through the service API.

**Status.** REVIEW. The implementation and 67 focused Core tests are
green. Independent spec review found the acceptance criterion below
requires `Internal` or `TransientFailure`, while this repository's
`ApiErrorKind` has neither and the implementation returns
`OperationFailed` for write/serialization failures and `AccessDenied`
for permission failures. Align the criterion with the supported result
contract or change the result contract, then independently re-review.
See [staging decisions](../decisions.md) for filenames and cleanup.

**Priority.** P1 (foundational for every ticket that persists state).

**Dependencies.** R-01 (identity primitives) so the write occurs
inside a resolved owned directory. Everything downstream (R-08,
R-09, R-10, R-11, R-13) depends on R-07.

**Affected files (planning only — do not edit yet).**
- `src/ExHyperV.Core/Research/Runs/ResearchRunService.cs` —
  `WriteAsync`.
- `src/ExHyperV.Core/Research/Labs/ResearchLabService.cs` —
  `WriteAsync`.
- Possibly a tiny shared helper
  (`src/ExHyperV.Core/Research/Runs/AtomicJsonPublish.cs`) encoding
  the staging-file + `File.Move(..., overwrite:true)` pattern used by
  the evidence writer today.

**Acceptance criteria.**

- [ ] Both writers serialize to a same-directory staging file (e.g.
      `run.json.tmp`, `lab.json.tmp`), flush, then `File.Move` with
      `overwrite:true` for atomic replace.
- [ ] Any failure (write, flush, move) leaves the previous manifest
      bytes intact and removes the staging file; the operation
      surfaces a specific error with `ApiErrorKind.Internal` or
      `TransientFailure`.
- [ ] `OperationCanceledException` is caught, staging file removed,
      previous manifest untouched, exception rethrown.
- [ ] No behavioural change under the success path; file layout and
      contents are unchanged for consumers.

**Positive and negative controls.**

- **Positive:** every existing run/lab persistence test
  (plan→write→get cycle, create→provisioned cycle) keeps the same
  assertions.
- **Negative:** readers that currently detect `manifest.malformed`
  for genuinely truncated files keep that detection; this ticket
  removes the *cause*, not the detector.

**Regression test requirements (write before implementation).**

1. `RunWrite_AbortedMidSerialize_PreservesPriorManifestBytes` — use
   a custom `JsonConverter` that throws after N bytes; assert prior
   bytes are byte-identical.
2. `LabWrite_AbortedMidSerialize_PreservesPriorManifestBytes` —
   same shape for lab.
3. `RunWrite_CancelledMidSerialize_PreservesPriorManifestBytes` —
   `OperationCanceledException` via a token tripped by the custom
   converter; staging file removed; prior manifest intact.
4. `LabWrite_FailsAfterBackendSideEffects_LeavesRecoverableState` —
   stub backend reports create-success, then `WriteAsync` fails;
   assert the service surfaces a recoverable error and the lab is
   not left in a half-persisted state that `GetAsync` can't read.
5. `Write_StagingFileNeverSurvivesFailure` — after each failure case
   above, enumerate the owned folder; assert only `run.json` /
   `lab.json` exists (no `.tmp`).
6. **Negative control:** `Write_SuccessPath_UnchangedBytesAndTimes`
   — successful write produces the same file contents and same
   mtime semantics as before (within OS tolerance).

**Verification procedure.**

1. Red tests 1–5 fail on current head.
2. Introduce atomic pattern; all go green.
3. Full Core suite totals unchanged; MCP suite unchanged.

**Definition of done.**

- Six tests pass.
- No `File.Create(manifestPath)` remains on the write paths.
- `.tmp` staging file name is documented in `decisions.md`.
