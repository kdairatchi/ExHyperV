# R-14: Stable digest inventory and inner/outer manifest cross-check

**Source finding IDs.** Claude #6 (`ResearchEvidenceBundleWriter.cs:141`).
ORACLE: CONFIRMED · High · Medium · P1.

**Confirmed root cause.** `BuildEvidenceManifestAsync` records a
per-artifact SHA-256 into `evidence-manifest.json`; moments later
`WriteManifestSha256Async` re-hashes the same files for
`manifest.sha256`. Between the two passes, if an artifact is
mutated, the inner inventory and the outer checksum diverge.
`VerifyAsync` only cross-checks `manifest.sha256`, so a bundle with
inconsistent inner/outer entries can still verify.

**Note on reachability.** ORACLE records that the synchronous
runner and its Cleanup phase ordinarily finish before finalization,
so the "late adapter write" scenario is not routine. The ticket
still lands the stable-digest + cross-check control because it is
the right shape for evidence integrity under ADR-0001 and because
non-adapter writers (third-party processes, retried I/O) are
plausible.

**Status.** VERIFIED after independent review and 76 focused Core passes. A present inner evidence manifest must be listed in the outer checksums. Raw checksum-only bundles remain supported.

**Priority.** P1.

**Dependencies.** R-03 (safe inventory supplies the artifact list),
R-11 (authoritative completion is stable at finalize time).

**Affected files (planning only — do not edit yet).**
- `src/ExHyperV.Core/Research/Runs/ResearchEvidenceBundleWriter.cs`
  — fuse the two hashing passes.
- `src/ExHyperV.Core/Research/Runs/ResearchEvidenceVerifier.cs`
  — add inner/outer reconciliation.

**Acceptance criteria.**

- [ ] Each artifact is hashed exactly once; the resulting digest is
      used in both `evidence-manifest.json` and `manifest.sha256`.
- [ ] If an artifact's bytes change between opening and the hash
      finish (detected via file-length/file-stat or a locked read),
      the commit is refused with `bundle.artifact.mutatedDuringCommit`.
- [ ] `VerifyAsync` reads both manifests and asserts that every
      `evidence-manifest.json` artifact row's `Sha256` matches the
      corresponding `manifest.sha256` row for the same relative
      path; mismatch is a hard failure.
- [ ] Existing outcomes (static evidence verifies, post-commit
      tampering is detected, missing file detected, writing sidecar
      flagged as incomplete) are retained.

**Positive and negative controls.**

- **Positive:** `ResearchEvidenceVerifierTests.Verify_FreshlyWrittenBundle_Succeeds`
  and `ResearchEvidenceBundleWriterTests.Finalize_WritesAllThreeFiles_InFinalNames`
  keep passing.
- **Negative:** a controlled bundle authored to have divergent
  inner/outer rows (post-finalize tampering of only one file) is
  refused by verify, not silently accepted.

**Regression test requirements (write before implementation).**

1. `Finalize_ArtifactMutatedBetweenRecordAndChecksum_RefusesCommit`
   — custom stream mutates bytes mid-pass; commit refused with
   `bundle.artifact.mutatedDuringCommit`.
2. `Finalize_RecordsOneDigestPerArtifact_UsedInBothManifests` —
   hash spy observes exactly one hash per artifact.
3. `Verify_ConflictingInnerAndOuterRows_IsRefused` — build a
   controlled bundle with divergent rows; verify fails.
4. `Verify_ConsistentBundle_StillVerifies` — negative control.

**Verification procedure.**

1. Red tests 1–3 fail on head.
2. Fuse hashing passes and add verifier cross-check; green.
3. All 14 existing evidence tests (verifier + T10d + reparse) stay
   green.
4. Full Core suite totals unchanged.

**Definition of done.**

- Four tests pass.
- `bundle.artifact.mutatedDuringCommit` registered as a diagnostic
  label.
