# 0001 — Evidence verification is checksum-based; authenticated provenance is deferred

Date: 2026-12-29
Status: Accepted

## Context

The Research Workbench produces evidence bundles for authorized bug-bounty
validation. Two distinct properties a reader might want from a committed
bundle:

- Evidence integrity: the bytes on disk match what was committed.
- Authenticated provenance: cryptographic evidence that an identified
  producer created this bundle at an identified time.

The second requires key management: producer signing keys, a trust anchor
the verifier uses to decide which signatures to accept, rotation,
revocation, and time-stamping. For a single-researcher workbench on a
Windows host, that infrastructure is substantial.

## Decision

v0.1 implements evidence integrity only, via SHA-256 recorded at commit
time and recomputed at verify time. Verification results report integrity
as confirmed-or-not, and report authenticated provenance as "not
evaluated". The two properties are reported in distinct fields so a reader
can never conflate "hashes still match" with "we know who made this".

The `verify` operation and its MCP surface use the word "verify" to mean
checksum verification. If authenticated provenance ships later, it will
appear as a separate reported property; the current `verify` contract will
not be redefined.

## Consequences

Positive:

- No PKI, no key management, no trust anchor configuration for v0.1.
- The integrity contract is small and clear: hashes in, hashes out.
- Later work can add authenticated provenance as an additive property
  without breaking existing bundles or verifier contracts.

Negative:

- A reader who assumes "verify" means "signature verified" will be wrong.
  The glossary and the verification result both call this out explicitly;
  the risk is the word "verify" in casual use.
- An adversary with write access to the bundle can rewrite both the files
  and `manifest.sha256`, and integrity verification will succeed. Only
  authenticated provenance would catch that; the workbench does not catch
  it in v0.1.

## Alternatives considered

- Minisign / signify over `manifest.sha256`. Rejected for v0.1: still
  needs key distribution, and v0.1 has only one researcher on one host.
- Embed the signature in `manifest.sha256`. Rejected: couples the
  integrity record to a specific signing scheme; harder to add signatures
  later without breaking older bundles.
