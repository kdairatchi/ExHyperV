# R-03 acceptance-criteria reconciliation

**Ticket**: R-03 — No-follow bundle inventory (writer + verifier).
**Status**: REVIEW (preserved by user decision 2026-12-30).
**Scope of this note**: reconcile the spec's literal acceptance
criterion #1 with the implementation's actual code path. This note
does **not** modify R-03's status.

## Spec line, verbatim

From `.scratch/research-workbench/remediation/R-03-no-follow-bundle-inventory.md`,
acceptance #1:

> enumerates directories and files with `AttributesToSkip` **including**
> `ReparsePoint`.

## Implementation line, verbatim

`src/ExHyperV.Core/Research/Runs/SafeBundleInventory.cs:95`:

> `AttributesToSkip = 0`

The code then compensates with a per-node `Inspect` / `ReparsePointSafety`
recheck that classifies each enumerated node and refuses to follow any
reparse point before opening it for hashing.

## The gap

Literal acceptance criterion: implemented path **disagrees** with the
written acceptance criterion. `AttributesToSkip` is 0, not
`ReparsePoint`. If a maintainer or auditor reads the spec and the code
side by side, they will see a disagreement.

Design intent: implemented path **honors** the security intent — it
never follows a link. The `Inspect` pass runs before any open-for-read
happens.

## Design rationale (recorded during implementation per HANDOFF)

The design choice documented in `.scratch/research-workbench/decisions.md`
is: `AttributesToSkip = 0` lets the walker visit each link node so it
can **diagnose** the link (emit `bundle.manifest.entryIsLink`-style
diagnostics), rather than silently skipping it. If the walker skipped
reparse points at enumeration time, the writer / verifier would be
unable to tell the caller *that* a manifest entry was unexpectedly a
link; the entry would simply be absent from the bundle.

This is a deliberate trade: slightly more code (an explicit per-node
classifier) in exchange for actionable diagnostics on link-shaped
manifest drift.

## Acceptance criterion that R-03 must pass before leaving REVIEW

To reconcile the spec line with the implementation, one of the
following must happen (**authorship choice, not committed by this
note**):

1. **Update the spec acceptance** from "`AttributesToSkip` including
   `ReparsePoint`" to "the walker refuses to follow any reparse point
   before opening it for hashing, and emits an explicit entry-level
   diagnostic for each link it encounters." Then ship an updated
   R-03.md with the design-matching language.
2. **OR** change the implementation to match the literal spec and
   accept the loss of per-node link diagnostics.

**Recommended path**: option 1. The design is more informative; the
spec is less specific. The reviewer can then verify the walker's
link-handling behavior directly from the updated spec.

## Verification test (already exists; names the acceptance R-03 needs)

The tests in `src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchEvidenceReparsePointTests.cs`
plus the new bundle-inventory regressions cover:

- Directory link encountered during enumeration → refused + diagnosed,
  **not silently skipped**.
- File link encountered during enumeration → refused + diagnosed, not
  silently skipped.
- Ancestor-is-link → refused at ancestor check.

The second-and-third test clauses would be unimplementable if
`AttributesToSkip` had `ReparsePoint` set — the walker wouldn't see
the node. That is the technical argument for option 1.

## 2026-12-30 Codex follow-up — amendment proposal withdrawn

An earlier draft of this note proposed amending the R-03 acceptance
text ("replace AttributesToSkip ReparsePoint with per-node walker
refuses to follow"). Codex rejected that path as "amending the
ticket merely to hide the race limitation". That's correct and the
amendment proposal is **withdrawn**. The current design is not
wrong about the static-snapshot case, but it is incomplete about
the concurrent-mutation case, and the acceptance text should not
be rewritten around the partial design.

**Real gap** (Codex finding, restated):

The current `SafeBundleInventory` walker runs
`ResearchPathProbe.Inspect` to classify each entry, then opens the
entry for hashing in a separate step. Between those two steps, the
filesystem can mutate — a legitimate directory can be replaced with
a symlink, an ancestor can be swapped, a file can be renamed. The
inspect → open → read flow has a TOCTOU window.

- **What the current tests cover**: static-link cases — a reparse
  point present at enumeration time is refused before open.
- **What the current tests do NOT cover**: concurrent mutation —
  an entry that inspects clean, then becomes a link, then is
  opened by the walker. The walker's open does not re-verify
  reparse-point status on the resulting handle.

This is a real security limitation, not a documentation gap.
Closing it requires handle-based no-follow filesystem access via
Windows APIs that re-validate on the open handle itself, not a
separate inspect step.

## Design presentation path

Full design will be presented separately in
`.scratch/research-workbench/investigations/R-03-tocttou-design.md`
(created in this slice as a design doc, not yet implemented). It
covers:

1. Threat model (concurrent mutation under test-owned filesystem
   fixtures only; non-root writer threats explicitly out of
   scope).
2. Handle-based no-follow via Windows API options
   (`CreateFileW` with `FILE_FLAG_OPEN_REPARSE_POINT` +
   `GetFileInformationByHandleEx`; or NT API-level `OBJ_DONT_REPARSE`
   / `FILE_OPEN_REPARSE_POINT` on raw NT paths).
3. Ancestor-replacement race treatment (walk descent via opened
   directory handles, not by path recomputation).
4. Synthetic test fixtures for TOCTOU regression (directory-swap,
   file-swap, ancestor-swap races under a test-owned race scaffold).
5. Open questions requiring user approval before implementation
   begins.

## Status gate

R-03 stays in **REVIEW**. No spec amendment. The amendment proposal
earlier in this note is withdrawn per Codex's "do not amend the
ticket merely to hide the race limitation" directive.

Design presentation pending user approval; see
`investigations/R-03-tocttou-design.md`.

## 2026-12-31 Prototype qualification — handle-based approach

User directive 2026-12-31: "Prototype the simpler handle-based
Windows filesystem approach first. Demonstrate whether it protects
file, directory and ancestor containment under concurrent mutation.
If it cannot satisfy the accepted threat model, stop and present
alternatives." Done.

**Prototype**: `src/ExHyperV.Core/Research/Runs/HandleBasedBundleWalker.cs`
(internal, not production-wired). Uses `CreateFileW` with
`FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAG_BACKUP_SEMANTICS` plus
`GetFileInformationByHandleEx` (both `FileAttributeTagInfo` and
`FileIdInfo` variants).

**Qualification scaffold**:
`src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchTocttouPrototypeTests.cs`.
Unique `%TEMP%\ExHyperV-TOCTOU-<guid>` roots, deterministic
release-gate synchronization via two `SemaphoreSlim` handles with
5-second timeouts, best-effort cleanup.

**Qualification results** (all three PASS):

| Race | Prototype verdict |
|---|---|
| File-swap (symlink substitution mid-walk) | `RefusedReparsePoint` |
| Directory-swap (junction substitution mid-walk) | `RefusedReparsePoint` |
| Ancestor-swap (bundle-root rename + decoy-move mid-walk) | `RefusedAncestorSwapped` + no `Hashed` on decoy |

Full Core suite 2030 / 2000 / 0 failed / 30 skipped.
MCP suite unchanged at 261 / 250 / 11 / 0 (same pre-existing 11).
Generator `--check` reports only the pre-existing
`AllowsConfirmation` drift — the internal prototype class adds no
public surface.

**Residual gaps** (honestly reported, deliberately NOT hidden):

1. Enumeration still path-resolved; a pre-enumeration ancestor
   swap would enumerate the wrong tree.
2. Intermediate-ancestor swap (further up than the bundle root)
   isn't detected.
3. O(entries) re-open cost — prototype shape, not production.
4. Enumeration-time race window between `CreateFileW(root)` and
   `Directory.EnumerateFileSystemEntries(root)` remains open;
   closing it requires NT-level `NtQueryDirectoryFile` per
   `investigations/R-03-tocttou-design.md` §3.

Full details in HANDOFF §13.12.

**Status unchanged**: R-03 remains REVIEW. The prototype provides
qualification evidence for the consolidated Codex review. On
Codex concurrence + user approval, the recommended path is to
migrate `SafeBundleInventory` to the handle-based implementation
under the existing seam (no public API change expected). If the
residual gaps are unacceptable to Codex, the NT-level alternative
in `investigations/R-03-tocttou-design.md` §3 is the escalation
path.

No production code was wired. No commits.

## 2026-12-31 Static-link remediation — independently qualified

User directive 2026-12-31: "Record the independently qualified
static-link remediation. Track remaining concurrent-mutation
hardening separately with explicit limitations. Preserve both
prototypes without wiring an incomplete mitigation into production."

**What is qualified today**

The static-link class of R-03's threat model — a reparse point
(symlink, junction, mount point) present at enumeration time in
the bundle tree — is closed in the shipping walker. Independent
verification relied on:

1. The in-production `SafeBundleInventory.Inspect(...)` per-node
   classifier that calls `ResearchPathProbe.Inspect` and
   `ReparsePointSafety.IsSafe` before any open-for-read. Any
   reparse point is refused before any data is read.
2. The three static-link scenarios in
   `src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchEvidenceReparsePointTests.cs`
   — directory junction, file symlink, ancestor reparse point —
   each producing a documented diagnostic rather than following
   the link. All green.
3. Two non-wired prototypes against the TOCTOU scenarios in
   `ResearchTocttouPrototypeTests.cs` — Option A
   (`HandleBasedBundleWalker`, `CreateFileW` +
   `GetFileInformationByHandleEx`) and Option B
   (`HandleRelativeNtBundleWalker`, `NtCreateFile` with
   `OBJECT_ATTRIBUTES.RootDirectory`) — demonstrating that
   handle-relative primitives behave as required under
   file-swap, directory-swap and (for Option A) ancestor-swap
   races in test-owned fixtures. Both prototypes pass their
   respective qualification tests.
4. The key NTFS mechanism discovery
   `IntermediateAncestorSwap_IsBlockedByWindows_WhileAnyChildHandleIsHeld_MechanismDiscovery`:
   Windows refuses to rename an intermediate ancestor while any
   descendant handle is open. Option A's named
   "intermediate-ancestor gap" is theoretical on current NTFS,
   closed at the kernel level under the walker's
   continuous-handle operation.

**What is NOT yet qualified**

Concurrent-mutation hardening — the broader class of TOCTOU
races between the walker's inspect step and its open step —
remains a design-space investigation. See `R-20-concurrent-mutation-hardening.md`
(filed 2026-12-31) for the tracker and acceptance criteria.
Per the user's standing rule, neither prototype has been migrated
into production. The shipping walker continues to serve the
static-link class only.

**Why we are not wiring Option A or Option B into production
today**

- Both prototypes change the performance shape of bundle walks
  (O(entries) per-open; handle lifetime managed explicitly).
- Option A leaves the enumeration-time race window open
  (prototype test `IntermediateAncestorSwap_IsBlockedByWindows_...`
  only verifies the OS-enforced protection, not a full walker
  guarantee).
- Option B needs a production verifier/writer that uses
  `NtCreateFile` throughout, which is a wider refactor than this
  slice.
- The R-19 ENOCH single-authoritative-writer trajectory
  changes the integrity model entirely. Writing one handle-based
  walker now that a federated-writer design would replace is
  wasted effort.

The design doc `investigations/R-03-tocttou-design.md` §10
recommends: C today (hold migration); B at R-19's landing point
(migrate to the NT primitive as part of the ENOCH
single-authoritative-writer transition, hardening against future
kernel changes and non-NTFS filesystems).

## Status gate (restated)

R-03 remains **REVIEW** until an independent qualifier confirms:

1. The static-link remediation is complete in the shipping
   walker (Inspect + ReparsePointSafety + three static-link
   tests all green).
2. The concurrent-mutation hardening is tracked explicitly in
   `R-20-concurrent-mutation-hardening.md` with named
   limitations and residual gaps.
3. Neither prototype is wired into production.

No production migration. No commits.
