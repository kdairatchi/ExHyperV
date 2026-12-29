# 09 — Evidence bundle writer and verifier (T8)

Status: in-progress (writer + verifier implemented and qualified at the current seam; T10d adds by-runId integration, path-link hardening, distinct missing/modified/extra/incomplete, checksum vs provenance)
Type: task
Slice: 1b
Original ID: T8
Blocked by: 08
Size: M

## Outcome

`EvidenceBundleWriter.WriteAsync(RunContext, artifacts, ct)` lays out an
evidence bundle on disk per the spec. `EvidenceBundleVerifier.VerifyAsync(bundlePath, ct)`
re-hashes every file and compares with `manifest.sha256`, detects
tampering, detects missing files, and returns a typed report.

## Files to touch

New under `src/ExHyperV.Core/Research/Evidence/`:

- `IEvidenceStore.cs`
- `EvidenceBundleWriter.cs`
- `EvidenceBundleVerifier.cs`
- `EvidenceLayout.cs` — pure functions for the bundle path shape.
- `ManifestSha256Format.cs` — write + read in
  `<sha256>  <path-relative-to-bundle>\n` format (same as GNU `sha256sum`).

Tests at `src/ExHyperV.Core.Tests/Research/Evidence/`:

- `EvidenceBundleWriterTests.cs` — manifest contains every file in the
  bundle; `run.json` is at the root; `artifacts/` holds adapter outputs;
  `redaction.json` carries `"status": "not-applied"` in Slice 1b.
- `EvidenceBundleVerifierTests.cs` — pass on clean; detect byte tamper;
  detect missing file; detect added file; detect truncated manifest.

## Test expectations

- Bundle root is `%LOCALAPPDATA%\ExHyperV\Research\evidence\<runId>\`.
- `manifest.sha256` itself is **not** in its own manifest (recursive).
- `run.json` is included in the manifest.
- Writer never follows symlinks. Reader errors on symlinks inside bundles.
- File permissions on `evidence\<runId>\` are user-only (ACL) on Windows.

## Notes

- Verifier returns `EvidenceVerificationReport` with per-file status so
  researchers can see which file drifted. No early-exit on first mismatch.
- Streaming hash only. `FileStream` → `SHA256.HashData(stream)`.
