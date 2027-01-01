# R-19: ENOCH-federation cross-process coordination for evidence writers

**Status**: BACKLOG (proposed, not started).
**Priority**: **Release blocker for ENOCH federation**, not for
ExHyperV's current standalone shipping posture.
**Source**: Codex 2026-12-30 R-08 scope correction; HANDOFF §13.11.

## Problem

`ResearchRunTransaction` is strictly **process-local**:
`src/ExHyperV.Core/Research/Runs/ResearchRunTransaction.cs:14-16`
shows a static `Dictionary<string, Entry>` of `SemaphoreSlim` keyed by
canonical owned-directory path. Two processes targeting the same
evidence root receive no mutual-exclusion guarantees from this
primitive. They coordinate only via OS filesystem sharing semantics
documented in R-07's real-semantics matrix.

For ExHyperV's current standalone operation (one process acts as the
authoritative service; MCP is a transport over the same process via
`ExHyperV.Mcp.exe` which hosts the Core services directly), this is
fine. For ENOCH's planned broker + per-provider runtime federation
(multiple processes writing to a shared evidence root), it is not.

## Why not fix now

- ExHyperV standalone does not have the two-writer scenario today.
- The right fix depends on ENOCH's broker architecture, not on
  ExHyperV's internal design.
- User's recommended path is **single-authoritative-writer**
  (R-08 reconciliation note, 2026-12-31). That removes the
  cross-process lock question entirely — one broker writes, others
  observe. This is an architectural decision, not an R-19
  implementation detail.

## Why it is a release blocker for ENOCH federation

- Without coordination, two writers can:
  - Corrupt the manifest (one's atomic swap wins; the other's
    changes are lost silently).
  - Produce inconsistent completion records (races between the
    run manifest and the completion marker).
  - Mislead verifiers (bundle hash + manifest hash drift).

## Dependencies

- Blocked by: ENOCH broker architecture ADR (not yet drafted; the
  user's own call). Possibly blocks R-05/R-09 if those tickets
  touch the writer layer.
- Related to: ADR 0003 (shared evidence contract, Proposed) which
  should name the writer identity.

## Design option space (for future ADR)

1. **Single-authoritative-writer** (recommended by user 2026-12-31).
   One process holds write authority; others submit via IPC. No
   cross-process lock needed.
2. Lock file with `FileShare.None` hold for the transaction duration.
3. Named Windows mutex.
4. SQLite journal co-located with the evidence root.

Recommendation: option 1 unless federation grows out of a simple
broker shape.

## Acceptance (for when it's picked up)

- ADR drafted that fixes the chosen approach.
- Writer identity recorded in evidence manifests (consistent with
  ADR 0003 pending).
- Regression test under a multi-process scaffold: two writer
  processes attempt the same transition; exactly one wins,
  the other observes a defined outcome (likely refusal, consistent
  with the broker-writes-only pattern).
- If implemented: the `ResearchRunTransaction` primitive gains a
  clearly-labelled "process-local" qualifier at its type level,
  since the cross-process mechanism will be separate.
