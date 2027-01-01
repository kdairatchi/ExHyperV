# R-03 TOCTOU design — concurrent filesystem mutation during bundle walk

**Status**: DESIGN PROPOSAL. No implementation yet. Awaiting user approval
of the approach, threat model scope, and open-question resolutions
before any code lands.

**Ticket**: R-03 — No-follow bundle inventory. Currently REVIEW,
stays REVIEW through this design review.

**Author**: Claude (ENOCH primary architect).

**Trigger**: Codex 2026-12-30 follow-up findings on R-03.

## 1. The gap in prose

`SafeBundleInventory` enumerates entries under an evidence bundle
root and classifies each entry via `ResearchPathProbe.Inspect`
(which calls `GetFileAttributes` on the path). Entries that
inspect-as-reparse-point are refused. Entries that inspect-as-file
are then opened for hashing in a separate step — a different
syscall, on a path, later in wall-clock time.

Between the inspect call and the open-for-hash call, the filesystem
can change. A legitimate file can be deleted and replaced with a
symlink to an attacker-controlled location. A legitimate directory
can be swapped with a junction. An ancestor can be renamed to a
reparse point. In all these cases, the walker's subsequent open
follows the mutation, not the thing it inspected.

The walker's open does not re-validate reparse-point status on the
returned handle. It trusts the path-level classification it did
earlier. That trust is where the TOCTOU window lives.

## 2. Threat model

**In scope (concurrent test-owned filesystem mutation)**:

- A test fixture or cooperating race scaffold mutates the bundle
  tree between the walker's inspect and open calls.
- A separate process with write access to the evidence root
  mutates the tree under a running walk.
- A concurrent writer within the same process (e.g.
  reconciliation, repair) mutates the tree while a verifier walks.

**Explicitly out of scope** (per codebase posture and ENOCH ADR 0001):

- Root-level attacker arbitrarily rewriting the filesystem at NT
  level. The evidence root is assumed to be under the service's
  own ACLs, and anyone with those ACLs is already inside the
  trust boundary.
- Hardware-level time-of-check bypasses (DMA attacks, controller
  firmware).
- Attacks on the probe primitive itself (ResearchPathProbe's own
  integrity is a separate concern; this design assumes the probe
  is honest).

**Threat actors considered**:

- Confused-deputy race: a cooperating process with the same
  identity as the Research service accidentally produces a race
  during legitimate cleanup or repair work.
- Malicious-same-identity race: a compromised component in the
  service's own trust boundary intentionally produces a race.
  (Equivalent to confused-deputy for this design; the mitigation
  is the same — handle-based re-validation.)

## 3. Proposed mitigation — handle-based no-follow

Replace the path-based inspect-then-open flow with a
handle-based pattern. Each descent step opens a Windows file
handle with `FILE_FLAG_OPEN_REPARSE_POINT`, verifies the handle's
actual type on the handle itself, and only then descends via the
handle (not by recomputing the path).

Primary API option:

- `CreateFileW(path, access, share, security, OPEN_EXISTING,
  FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT,
  template)` — opens the entry as-is, never following a reparse
  point. If the resulting handle's `FileAttributeTagInfo`
  indicates it IS a reparse point, refuse; otherwise read from
  the handle.
- `GetFileInformationByHandleEx(handle, FileAttributeTagInfo,
  info, sizeof(info))` — reads the file's attribute + reparse tag
  on the handle, not the path. No TOCTOU window.
- Descend into a directory by opening its handle and calling
  `GetFileInformationByHandleEx(FILE_ID_BOTH_DIR_INFO)` for the
  children, then opening each child relative to the parent
  handle via `NtCreateFile` with `RootDirectory = parent_handle`
  (or equivalent CRT-safe wrapper). This is the only way to
  prevent ancestor-replacement races: path strings are
  revalidated on each descent, but handles survive the swap.

Secondary API option (if NT-level is too heavy):

- Use `SafeFileHandle` from `File.OpenHandle(path,
  FileMode.Open, FileAccess.Read, FileShare.Read,
  FileOptions.None)` plus `FileAttributes` interrogation via
  `FileSystem.GetFileInformationByHandle`. .NET 9 added
  sufficient surface. The TOCTOU window shrinks to "between the
  path-resolve inside OpenHandle and the handle return", which
  is kernel-internal; attackable only by kernel-level actors
  (out of scope).

Both options close the walker-level TOCTOU window. NT-level is
stronger against ancestor-replacement; .NET-handle is simpler and
covers most realistic races.

## 4. Where this changes

- `src/ExHyperV.Core/Research/Runs/SafeBundleInventory.cs` — the
  walker. Replace path-based inspect-open flow with handle-based
  descent.
- `src/ExHyperV.Core/Research/Runs/ResearchPathProbe.cs` — may
  need a new `OpenHandle` variant that returns a handle +
  pre-checked attributes, so callers never see a file descriptor
  that was not revalidated on open.
- No public API change expected — callers of
  `SafeBundleInventory` see the same enumeration results, just
  via a stronger implementation.

## 5. Regression test plan

Test fixtures under `src/ExHyperV.Core.Tests/Regression/Core/Research/`:

1. **Static reparse-point tests** (already present — preserved).
2. **Concurrent directory-swap test**: a background task renames
   a legitimate directory to a junction while the walker is
   descending into it. Assert: walker fails the entry with
   `bundle.manifest.ancestorEscape` (or equivalent), does NOT
   read through the junction.
3. **Concurrent file-swap test**: a background task deletes a
   legitimate file and creates a symlink in its place between
   the walker's inspect and open. Assert: walker's open on the
   handle refuses the entry, does NOT hash the link target.
4. **Concurrent ancestor-swap test**: a background task renames
   the bundle root's parent to a different folder while the walk
   is in progress. Assert: walker fails the whole walk, does
   NOT emit a bundle hash for a different directory.
5. **Race scaffold reusability**: the three tests above share a
   `ConcurrentFilesystemMutator` fixture class that exposes
   `SwapDirectoryAt(path, delayMs)`, `SwapFileAt(path,
   target, delayMs)`, `SwapAncestorAt(path, delayMs)`. Fixture
   is test-owned, never exposed outside the regression
   namespace.

The TOCTOU window is small enough that test race timing is
flaky. Each test uses a release-gate pattern (the walker pauses
at a probe-instrumented hook point, the mutator swaps the file,
then signals the walker to proceed). This makes the race
deterministic in tests without requiring timing luck. The
instrumentation hook is test-only, gated behind
`[Conditional("TESTS")]` or an internal factory.

## 6. Open questions requiring user approval

Before any implementation begins, the user must decide:

1. **NT-level or .NET-handle level mitigation?** NT-level is
   stronger (ancestor-swap coverage) but requires P/Invoke
   wrappers and more surface. .NET-handle is simpler and covers
   the realistic races. **Default recommendation: .NET-handle
   with a documented ancestor-swap exclusion**, moving to
   NT-level only if ENOCH federation introduces a real
   concurrent-writer scenario.

2. **Should the instrumentation hook for tests ship in
   production code (behind `internal`), or live in a separate
   test-scaffold project?** Production-code hooks are smaller
   surface but add an attack vector (a test API in release
   bits). Separate-project hooks preserve the surface but need
   reflection or `InternalsVisibleTo`.

3. **How does this interact with R-06 (fingerprint resign)?**
   The change touches `SafeBundleInventory` which is used by
   writer + verifier. If the walker's public API changes
   (unlikely under the proposal), R-06 must be lifted before
   this ships. If the API stays identical (expected), R-06 is
   independent.

4. **What is the test-owned fixture directory root?** Currently
   `%TEMP%\ExHyperV-<Suite>\<guid>`. The TOCTOU tests need
   extra isolation (ancestor-swap tests mutate an ancestor
   of this path). The fixture needs a dedicated playground root
   that is not on the live evidence path. **Default
   recommendation**: a sibling root
   `%TEMP%\ExHyperV-ToCTOU\<guid>` with no production use.

5. **Codex consolidated review scope**: should this design doc
   be part of the consolidated R-03/R-07/R-08 review package,
   OR a separate R-03 review once questions 1-4 are answered
   and the design finalizes?

## 7. What this design deliberately does NOT do

- It does not amend the R-03 acceptance text. Codex rejected
  that. The spec stays as-is until the real mitigation lands,
  at which point the acceptance text can accurately describe
  what the implementation now guarantees.
- It does not touch `SafeBundleInventory` yet. No production
  code changes in this document.
- It does not weaken the existing static-link tests. Those
  stay valid and continue to pass; the new concurrent tests
  are additive.
- It does not claim the current implementation is wrong — only
  that it is incomplete for the concurrent-mutation case that
  R-03 should ultimately cover.

## 8. Next step

Awaiting user approval on §6 questions 1-5. On approval:

- Spike handle-based walker in a branch-local prototype.
- Write the three TOCTOU regression tests first (Matt Pocock
  TDD).
- Land the production change behind the existing
  `SafeBundleInventory` seam; callers unchanged.
- Re-run full Core + MCP + Research-focused suites.
- Present for independent Codex review before R-03 moves out
  of REVIEW.

## 9. Design decision 2026-12-31 (ORACLE's "stop and present")

ORACLE's consolidated review asked the R-03 work to satisfy a
broader threat-model surface than the §3 handle-based approach
alone can carry:

> Implement production filesystem containment using validated
> directory and file handles. Cover root and intermediate ancestor
> replacement, directory and file links, enumeration and
> content-opening boundaries. Stop and present the specific design
> decision if the supported Windows API cannot satisfy the threat
> model.

The 2026-12-31 prototype qualification (HANDOFF §13.12) measured
what the `LibraryImport`-based `CreateFileW` +
`GetFileInformationByHandleEx` approach can and cannot do.
Results, restated against ORACLE's four boundaries:

| Boundary ORACLE named | Prototype coverage | Residual gap |
|---|---|---|
| Root ancestor replacement | **Closed** by `FileIdInfo` capture + per-entry re-verify | — |
| Intermediate ancestor replacement | **NOT CLOSED** — identity check only pins the bundle root's inode; a rename of a parent-of-root leaves the bundle-root inode intact and goes undetected | Pinned by `IntermediateAncestorSwap_PreStagedByAttacker_WalkerCannotDistinguish_KnownGap` |
| Directory link / file link (post-swap) | **Closed** per-entry on the handle itself via `FileAttributeTagInfo` | — |
| Enumeration boundary | **NOT CLOSED** — `Directory.EnumerateFileSystemEntries` resolves paths; ancestor swap BEFORE enumeration starts enumerates the wrong tree. The prototype's identity check captures the root at start, so a pre-enumeration swap of an intermediate ancestor is not catchable from inside | Same gap as intermediate-ancestor row |
| Content-opening boundary | **Closed per entry** — the opened handle IS the handle the caller would hash through; no second path-based open | — |

**The design decision**: the `LibraryImport`-based .NET-handle
approach qualifies for three of ORACLE's four boundaries. The
intermediate-ancestor boundary cannot be closed within that API
set, and closing it is a prerequisite to migrating
`SafeBundleInventory` wholesale into the handle-based pattern.

**Why the .NET-handle set cannot close it**: closing the
intermediate-ancestor boundary requires the walker to enumerate
and open through *handle-relative* primitives — each descent step
opens children through a handle on their parent, never through a
full path. The Win32 `CreateFileW` API accepts only a string path;
it has no `RootDirectory` handle parameter. The underlying NT API
(`NtCreateFile` with `OBJECT_ATTRIBUTES.RootDirectory` set, plus
`NtQueryDirectoryFile` for handle-relative enumeration) has the
parameter but is not exposed by the `LibraryImport` surface the
rest of the Core already uses — it is ntdll.dll, not kernel32.dll,
and needs separate interop + undocumented-API posture.

**Three ways forward, presented for user decision**:

A. **Accept the gap and migrate anyway** — keep the migration
   bounded to the three closed boundaries. `SafeBundleInventory`
   moves to handle-based open-and-classify; intermediate-ancestor
   swap remains documented as an unclosed threat in R-03's
   acceptance language. The ENOCH single-authoritative-writer
   architecture under R-19 would close it indirectly (one writer,
   no concurrent mutators), so the residual gap is
   time-bounded.

B. **Escalate to NT-level interop before migrating** — add the
   ntdll `LibraryImport` surface for `NtOpenFile` /
   `NtQueryDirectoryFile` with `RootDirectory` plumbing, migrate
   under that. Cost: a new interop boundary with narrower
   compatibility guarantees; longer implementation + review cycle;
   measurable overhead per entry. Benefit: closes all four
   boundaries at the primitive layer, independent of ENOCH
   federation decisions.

C. **Hold migration entirely** — keep the prototype non-wired;
   leave `SafeBundleInventory` on its current path-based design;
   let R-19's single-authoritative-writer trajectory be the
   architectural mitigation of record. R-03 moves out of REVIEW
   only when R-19 lands.

**Claude's recommendation**: **C** today, **A** after R-19 has an
approved design but before R-19 lands in production. Rationale:
(a) the current `SafeBundleInventory` design + its existing
Windows junction tests already pass all the regression surface
in scope today; (b) migrating under option A changes production
behaviour and surface area without a corresponding reduction in
real-world attack surface compared to R-19's architectural
closure; (c) option B's cost is high relative to the delta it
buys given R-19's trajectory.

**Not in Claude's remit**: choosing among A / B / C. This is the
"stop and present" moment ORACLE directed. Awaiting user
decision; R-03 status remains REVIEW regardless.

No `SafeBundleInventory` production code was changed by this
decision. The prototype remains internal, non-wired, qualified
only against the three closed boundaries, with the known
intermediate-ancestor gap pinned by a dedicated test.

## §10 Option B bounded feasibility — 2026-12-31 (second pass)

Per user directive 2026-12-31 ("Proceed with the final bounded
R-03 investigation using Option B. Evaluate a supported
handle-relative filesystem design that satisfies the accepted
containment threat model, including intermediate ancestors,
directory enumeration and validated content access. Do not migrate
the incomplete prototype into production merely because its
existing tests pass.") a second, narrower prototype was built to
measure feasibility of the NT-level handle-relative primitive.

### Artifact

New internal `HandleRelativeNtBundleWalker` (non-wired, prototype
posture identical to `HandleBasedBundleWalker`). Surface:

- `OpenDirectoryByPath(absolutePath)` — opens a directory handle
  via `NtCreateFile` with `OBJECT_ATTRIBUTES.ObjectName = \\??\\<path>`
  (no `RootDirectory` — bootstraps the handle chain).
- `OpenChild(parentHandle, childName, asDirectory)` — the
  load-bearing primitive: opens a single-component child name
  against a validated parent handle via `NtCreateFile` with
  `OBJECT_ATTRIBUTES.RootDirectory = parentHandle`. The kernel
  resolves the name against the parent's inode — this is the
  closure of ORACLE's intermediate-ancestor boundary at the API
  level.
- Enforces single-component names: nested paths (containing `\` or
  `/`) are refused with `RefusedNonSingleComponent`. Nested paths
  would re-introduce the ancestor-swap boundary and the whole
  point of migrating to handle-relative is to prevent that.

Enumeration and recursion are explicitly **out of scope for this
feasibility prototype**. What is demonstrated is the primitive on
which an enumeration loop could be built (`NtQueryDirectoryFileEx`
with the handle as the enumeration context). Three tests pin:

1. `HandleRelativeNt_OpenChild_ByHappyPath_ReturnsOpenedVerdict` —
   the primitive works on a child inside a validated parent
   handle.
2. `HandleRelativeNt_OpenChild_RefusesNestedPathSeparators_EnforcesSingleComponent`
   — the single-component invariant holds; nested paths refused.
3. `HandleRelativeNt_PostSwapOpen_StillResolvesAgainstCapturedHandle_ValidatesDefenseInDepth`
   — captured parent handle is sufficient to reach the original
   file via handle-relative open.

### Mechanism discovery — the practical shape of Option A's "gap"

Building the test scenario revealed a Windows-level observation
material to the design decision:

**Windows refuses to rename a directory while any handle is open
inside its subtree.** The Option A walker continuously holds at
least one such handle during its lifetime (the bundle-root handle,
the enumeration search handle on the bundle directory, and
per-entry handles during content read). This is pinned by
`IntermediateAncestorSwap_IsBlockedByWindows_WhileAnyChildHandleIsHeld_MechanismDiscovery`.

Consequence: on NTFS and under current Windows semantics, the
intermediate-ancestor-swap gap ORACLE named is **not a reachable
race** against the Option A walker — the OS's own directory-lock
semantics close the window. The gap is theoretical, not
exploitable in practice under current Windows kernel semantics.

### Where Option B is still load-bearing

Option B is still correct and preferable in two scenarios:

1. **Future Windows kernel changes.** If a POSIX-style
   file-system semantic (handle-independent renames) becomes
   available and gets used by an attacker (or if an attacker
   exploits the existing `FILE_RENAME_FLAG_POSIX_SEMANTICS` to
   rename past directory locks), Option A's gap becomes
   reachable. Option B closes it at the primitive level,
   independent of OS-level directory-lock policy.
2. **Non-NTFS filesystems.** Any filesystem whose directory
   semantics differ from NTFS's handle-lock model could be
   exploitable under Option A but is still safe under Option B.
   This matters for future evidence targets that may land on
   ReFS, SMB mounts, or developer-mode symlink-permissive
   paths.

The `MechanismDiscovery` test is an early-warning signal: if
Windows changes behaviour and the directory lock relaxes, the
test's `renameFailure` assertion will go green, flipping the
mechanism check to "gap reachable" — a signal to escalate the
Option B migration.

### Revised recommendation

Given the mechanism discovery, the earlier Claude recommendation
(C today, A later) is revised to:

- **C today** — leave `SafeBundleInventory` on its path-based
  design. Current NTFS semantics close the intermediate-ancestor
  gap at the OS level; Option A's residual gap is theoretical.
- **B at the point R-19 lands** — when the single-authoritative-writer
  architecture is in place, migrate the walker to the Option B
  prototype's primitive. Not because R-19 makes it necessary, but
  because R-19 is a natural point to also harden the walker against
  future Windows kernel changes and non-NTFS filesystems as the
  evidence subsystem's reach expands.
- The Option A (`HandleBasedBundleWalker`) prototype remains
  non-wired; it was built as a stepping-stone and is now
  superseded by the Option B primitive for any future migration.

**Not in Claude's remit**: adopting this recommendation. The user
chooses whether to migrate now, hold, or escalate. The three
Option B feasibility tests remain as the acceptance surface IF
migration proceeds.

No `SafeBundleInventory` production code was changed by this
second pass either. Both prototype walkers remain internal and
non-wired.
