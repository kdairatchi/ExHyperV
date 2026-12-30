# Glossary

Domain terms used by the Research Workbench. Pure definitions — no code,
no file paths, no implementation details. When a term in this file conflicts
with text elsewhere, this file wins; file a correction instead of drifting.

## Completion

The authoritative server-persisted summary of what the adapter runner
actually executed for one run — per-adapter metadata, per-phase outcomes,
per-phase artifacts. The completion for a run is produced by the runner at
the moment adapters finish, written to persistent storage, and is the only
source finalization consults. A caller-supplied "completion" is never
trusted: finalization reads the persisted record.

Related: [[Execution claim]], [[Evidence integrity]].

## Evidence integrity

The property of a committed evidence bundle whose on-disk bytes still match
the SHA-256 hashes recorded at commit time. Integrity is checksum-based: it
proves no file in the bundle has been silently modified, removed, or
replaced since commit. Integrity does NOT prove who produced the bundle or
that the bundle was produced on the stated host — that is
[[Authenticated provenance]].

Four distinct outcomes for a listed file: **Match**, **Modified**,
**Missing**. A file not listed in the manifest but present on disk is
**Extra** (legitimate post-commit annotation, or a stale leftover, but never
part of the integrity claim). A file still carrying the in-flight write
marker is **Incomplete** — the bundle crashed mid-write, not tampered.

## Authenticated provenance

A separate, stronger property than [[Evidence integrity]]: cryptographic
evidence that the bundle was produced by an identified producer at an
identified time, typically a digital signature over the manifest by a key
the verifier trusts. The workbench does not currently implement
authenticated provenance; verification reports integrity (checksum) as
either confirmed or not, and reports provenance as "not evaluated" so a
reader never conflates "hashes still match" with "we know who made this".

## Execution claim

A per-run exclusivity token. One researcher, one execute, at a time, per
run id. The claim is acquired before any adapter is invoked and refused for
a duplicate or concurrent attempt on the same run id. Claims prevent two
execute calls from racing and producing incoherent [[Completion]] records;
refusal is reported with a conflict error, not a retry.

## Canonical identity

The single accepted identifier for a research run or lab. References to the
same run or lab share this identity.

## Owned folder

The directory assigned to one canonical identity under its research storage
root. A run owns an evidence folder, and a lab owns a workspace folder.

## Resource identity binding

The relationship between a lab's canonical identity and the VM and
differencing disk assigned to that lab.

## Completion identity binding

The relationship between a Completion and the canonical identity of the
run whose execution it records.

## Identity mismatch

A disagreement between the selected canonical identity and the identity
declared by a stored record or implied by its bound resources.
