# R-02: Manifest-entry containment in the evidence verifier

**Source finding IDs.** Claude #1 (`ResearchEvidenceVerifier.cs:109`).
ORACLE: CONFIRMED · High · P0.

**Confirmed root cause.** `VerifyAsync` parses relative path tokens out
of `manifest.sha256` and feeds them straight into
`Path.Combine(bundleRoot, rel)` before opening and SHA-256-hashing the
result. Row syntax and hash hex are validated; **containment is not**.
A manifest row with `../` segments, an absolute path, or a UNC prefix
causes the verifier to open and hash an arbitrary host file and then
match its checksum against the row — an integrity attestation on files
outside the bundle, plus a disclosed hash that can serve as an oracle.

**Status.** VERIFIED. The first run of the 19 unsafe-entry cases failed as
expected with the recording filesystem boundary. After implementation and
independent review, 53 Core evidence tests and 4 MCP evidence tests passed,
with zero failures and skips in both selections. The registered MCP
invocation returned a successful tool envelope containing
`checksumVerified: false`, an empty file list, and
`bundle.manifest.entryEscape`. No live Hyper-V qualification was performed.

**Status.** VERIFIED. All 19 unsafe-entry cases failed before the fix.
After independent review, 53 Core evidence tests and 4 MCP evidence tests
passed, with zero failures and skips in both selections. The registered
MCP invocation returned a structured checksum failure with no file results.
Live Hyper-V qualification remains outstanding.

**Priority.** P0 (release gate).

**Dependencies.** R-01 supplies the resolved run identity and the lexical
owned-folder boundary. R-03 owns the no-follow filesystem walk and its
integration coverage. A path string that resolves inside the owned folder
still needs that filesystem check.

**Affected files.**
- `src/ExHyperV.Core/Research/Runs/ResearchEvidenceVerifier.cs` —
  entry parse and the hash open at line 181.

## Acceptance criteria

- [x] Keep the current checksum-row syntax and lowercase hex validation.
      Resolve each entry as a relative file path beneath the canonical
      owned folder. Reject empty or ambiguous path segments, parent hops,
      root-relative paths, drive-relative and drive-absolute paths, UNC and
      device paths, alternate streams, and other forms Windows can reinterpret
      as a different name. Both slash spellings may separate valid components.
- [x] Compare the resolved path with a separator-delimited canonical root
      using the host filesystem's path semantics. Require a strict descendant.
      Validate the manifest rows before probing or opening any row target.
      Use the same resolved path for existence checks and hashing.
- [x] Refuse an invalid entry with `bundle.manifest.entryEscape` and a
      non-verifying result. The public verification result retains the
      existing structured outcome and contains no checksum for a rejected
      target. Malformed checksum rows continue to report manifest corruption.
- [x] Preserve successful verification, changed and missing file outcomes,
      unlisted-file warnings, incomplete writes, missing manifests and
      cancellation behavior. Preserve ADR 0001's checksum-only contract.

## Test seams and controls

Exercise `ResearchEvidenceVerifier.VerifyAsync` with a temporary owned
folder and checksums over test bytes. At the entry boundary, inject a
recording file-access seam that observes existence probes and hash opens.
The spy must carry the same canonical path the production operation consumes.
Use a valid entry as the positive control and assert it generates an access
event. For invalid manifests assert zero row-target access events, including
when a valid row precedes the invalid one. A retained sentinel alone cannot
observe reads. Keep filesystem fixtures entirely inside temporary storage,
and model remote or device paths with the spy.

## Expected regressions

| Case | Expected result |
|---|---|
| Nested in-root file with either slash spelling in separate fixtures | Verifies with the same canonical file as the hash target. |
| Parent hops, mixed-separator parent hops or a sibling with a common root prefix | `bundle.manifest.entryEscape`, zero row-target probes or opens. |
| Drive-relative, drive-absolute, root-relative, UNC or device form | Same refusal before filesystem access to the row target. |
| Alternate stream, trailing dot or space, or invalid component | Same refusal and no checksum result for the target. |
| Valid row followed by invalid path | Manifest refuses before probing or hashing either row target. |
| Valid path with wrong bytes, missing target, malformed checksum, unlisted file or write sidecar | Existing result categories and diagnostics are preserved. |
| Registered `research_evidence_verify` with a safe invalid-entry fixture | Public result reports the manifest error and checksum verification fails. |
| In-root path resolving through a link | R-03 composition case. No linked target is opened. |

Run the existing verifier and reparse-point suites alongside the new
cases and record actual totals and host-dependent skips. R-02 is complete
when lexical containment and the registered verify outcome are demonstrated.
Track the link-composition case with R-03.
