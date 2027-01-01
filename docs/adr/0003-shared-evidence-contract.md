# 0003 — Shared evidence contract for ENOCH // ONE and ExHyperV

Date: 2026-12-30
Status: **Proposed**

## Context

ENOCH // ONE is the approved umbrella architecture: ExHyperV remains a
separate Windows-native runtime provider that federates with ENOCH
(legacy name: reaStudio) over explicit provider interfaces, not a code
merger. Both subsystems emit evidence today:

- **ExHyperV** emits `ResearchEvidenceBundle` under
  `src/ExHyperV.Core/Research/Runs/`, governed by ADR 0001
  (integrity-only, no authenticated provenance in v0.1) and ADR 0002
  (canonical identity + resource ownership).
- **ENOCH** emits `ArtifactEvidence` and defines a "unified evidence
  schema" concept in its `GLOSSARY.md`: *"the single shared shape every
  analyzer backend emits and every consumer reads, so evidence from
  different engines is comparable and merge-able rather than per-backend
  ad hoc."*

These are two shapes for the same logical thing. Reports and
cross-engine comparisons cannot absorb both without a per-source
adapter per downstream surface, which is the duplication the ENOCH //
ONE architecture is explicitly trying to avoid.

## Decision (proposed)

Adopt a single **shared evidence contract** that both ExHyperV and
ENOCH producers conform to. The contract is small by design — a
bundle manifest with canonical identity, entries with sha256 + tool
metadata + error codes, plus reserved extension points. Domain-rich
payloads live under namespaced extension keys, not at the top level.

This ADR does **not** author the wire format or pick JSON / CBOR /
Protobuf. Those are deferred to a separate schema document that
accompanies the accepted ADR. This ADR records *that* the contract
exists, *what invariants* it must honor, and *where* producers plug
into it.

## Invariants the contract must honor

### 1. Schema versioning

Every bundle names a `schemaVersion` as `MAJOR.MINOR`. Rules:

- **MAJOR** increments break reader compatibility. A reader at MAJOR
  N refuses a bundle at MAJOR N+1 with a specific error (not a silent
  parse).
- **MINOR** increments add fields. Readers ignore unknown fields;
  producers do not remove or repurpose fields within a MAJOR line.
- The initial version is `1.0`. ExHyperV at ADR 0001 posture and
  ENOCH at its current `ArtifactEvidence` shape are both candidates
  for the first-version baseline.

### 2. Compatibility

- **Forward**: a MINOR version increment is additive. A MAJOR-1.0
  reader reading a MAJOR-1.5 bundle must verify integrity and surface
  fields it understands; it must not fail because of unknown fields.
- **Backward**: a MAJOR-1.5 reader reading a MAJOR-1.0 bundle must
  accept the bundle. Field-level defaults are explicit per field,
  recorded in the schema document.
- **Stale readers**: the `schemaVersion` is itself part of the hashed
  manifest, so a reader cannot silently misinterpret bytes written
  under a different version.

### 3. Provenance (deferred, with reserved space)

Per ADR 0001, v0.1 of the contract is **integrity-only**. The
contract reserves two field groups under `provenance` so that a
future signing + trust-anchor implementation lands additively
(MINOR, not MAJOR). The reserved groups are:

- `provenance.producer` — identifies the producer process and run
  context (tool identity, SPDX license, ExHyperV `ToolMetadata.cs`
  pattern).
- `provenance.signature` — placeholder for the eventual signature
  bytes + trust-anchor identifier.

In v1.0, `provenance.signature` is always absent. A reader surfaces
authenticated provenance as "not evaluated", exactly as ADR 0001
specifies; the two subsystems agree on that wording.

### 4. Redaction

Evidence sometimes contains data a researcher must redact before
sharing a bundle externally (secrets, victim data, licensed content).
The contract provides:

- A per-entry `redactionPolicy` enum: `none`, `authorRedacted`,
  `requiresRedactionBeforeShare`.
- A redacted bundle is a legitimate bundle. Redaction replaces the
  entry's stored content with a canonical `REDACTED` sentinel **and**
  rewrites the entry's sha256 to be the sha256 of the sentinel, not
  of the original bytes. The pre-redaction hash is preserved under
  `originalSha256` so an authorized reader with the un-redacted
  bundle can match them.
- A reader that sees a `requiresRedactionBeforeShare` entry in an
  otherwise-unredacted bundle refuses to export the bundle as "safe
  to share" and surfaces the entry path for operator attention.

### 5. Resource ownership

Per ADR 0002, every evidence record binds `(runId, profileId,
bundlePath)` canonically. The shared contract names this triple
explicitly as `ownership`:

- `ownership.runId` — canonical form (ExHyperV's
  `ResearchIdentity.ResolveRun` or its ENOCH equivalent).
- `ownership.profileId` — canonical form plus the sha256 of the
  resolved profile bytes.
- `ownership.bundlePath` — canonical rooted path. **Caller-supplied
  values are ignored**; the producer resolves this from the run's
  owned folder.

A reader that sees an ownership mismatch between any field and the
bundle's own location on disk surfaces a specific error
(`bundle.ownership.mismatch`) and refuses to verify.

### 6. Tool identity + SPDX

Every entry names the adapter / tool that produced it:

- `tool.id` — stable name, not a display string.
- `tool.spdx` — SPDX license identifier (ExHyperV's
  `ToolMetadata.cs:25` pattern extended to every bundle entry).
- `tool.version` — the producer's version string.

A reader that aggregates findings across runs can group by tool,
and a legal review can enumerate the licenses that contributed to
a bundle.

## Consequences

### For ExHyperV

- `ResearchEvidenceBundleWriter` writes entries in the shared shape.
- `ResearchEvidenceVerifier` reads the shared shape. Its existing
  `bundle.manifest.entryEscape` short-circuit (R-02) and
  `bundle.ownership.mismatch` (R-01) survive as the contract's
  named errors.
- ADR 0001's integrity-only posture is preserved and quoted by this
  ADR.
- ADR 0002's canonical identity triple becomes the `ownership` field
  of the shared contract.

### For ENOCH

- Analyzer producers write to the shared shape. The ENOCH-internal
  `ArtifactEvidence` representation may remain, with a one-way
  translator to the shared shape on the wire.
- The unified evidence schema concept in ENOCH's `GLOSSARY.md`
  becomes a reference to this ADR.
- Campaign reporting consumes the shared shape as its source of
  truth across Hyper-V and Docker lab producers alike.

### For the integration seam

Provider-interfaces.md's Seam 3 is this contract. Seams 1 and 2
(provider MCPs and adapter plug-ins) deliver bundles that conform
to this ADR, so a downstream consumer sees one shape no matter
which lab or analyzer produced the bundle.

## Alternatives considered

- **Translate at the consumer**: each downstream reader implements a
  per-source parser. Rejected: locality is lost, every reader grows
  per-source cases, and a new producer forces every reader to
  update. The user's "avoid unnecessary rewrites" directive.
- **One subsystem's shape wins**: pick either `ResearchEvidenceBundle`
  or `ArtifactEvidence` and the other migrates. Rejected: each
  subsystem's shape carries fields the other does not need, and a
  unilateral winner forces the losing subsystem to maintain a
  compatibility layer forever.
- **Defer the contract**: wait until integration begins, then design.
  Rejected: integration decisions in Seams 1 and 2 need a stable
  evidence contract to talk against. Deferring makes the first
  integration ticket expensive and over-scoped.

## Scope boundaries

This ADR is **Proposed**. Acceptance requires:

- Independent review by a reviewer who did not draft the ADR.
- Dual acceptance — ADR authored in both `docs/adr/` trees (ExHyperV
  and ENOCH), with the same contract.
- A companion schema document that pins field types, lengths, and
  canonical byte-level encoding (JSON canonicalisation rules, or an
  equivalent for the chosen format).

Nothing in this ADR authorizes any production edit. The existing
`ResearchEvidenceBundle` and `ArtifactEvidence` implementations
remain untouched. Migration happens if and only if the ADR moves to
Accepted and an implementation ticket is explicitly opened.

## Related ADRs

- ADR 0001 — Evidence verification is checksum-based; authenticated
  provenance is deferred. This ADR preserves 0001's integrity-only
  posture and inherits its provenance-deferred language.
- ADR 0002 — Canonical research identity and ownership. This ADR
  surfaces 0002's identity triple as the shared contract's
  `ownership` field.
- (In ENOCH's tree, when authored) — shared-evidence-contract
  companion ADR, naming this ADR by reference.
