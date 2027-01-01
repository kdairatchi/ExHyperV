# R-20: Concurrent-mutation hardening for bundle inventory (TOCTOU)

**Status**: BACKLOG (filed 2026-12-31 per user directive).
**Priority**: **P3** — design-space investigation. Not blocking
ExHyperV's current standalone shipping posture. Explicit
limitations recorded below.
**Source**: R-03 reconciliation 2026-12-31 — the concurrent-mutation
class was separated from R-03's static-link class so the latter
can be qualified independently.

## Scope

Close the TOCTOU window between the `SafeBundleInventory`
walker's per-node `Inspect` step and its subsequent open-for-read
step for bundle writing, bundle verification, and the evidence
service's receipt enumeration. Concretely: ensure that a node
classified non-link at inspection time cannot be substituted with
a reparse point before the walker opens it.

## Explicit limitations of the current (shipping) walker

1. **Enumeration is path-based.** `Directory.EnumerateFileSystemEntries`
   resolves each child by combining the parent string with the
   entry name. An ancestor swap during enumeration would silently
   resolve against the attacker-controlled replacement.
2. **Per-node open is path-based.** After `Inspect` classifies
   a node as non-link, the writer / verifier / receipt enumerator
   opens the resulting path in a separate operation. Between
   those steps, the filesystem can mutate.
3. **Intermediate-ancestor race window at enumeration start.**
   `CreateFileW` on the bundle root happens before
   `EnumerateFileSystemEntries(root)`. The path resolution inside
   that enumerate call can see a mutated intermediate ancestor.
   Option A's prototype test
   `IntermediateAncestorSwap_IsBlockedByWindows_WhileAnyChildHandleIsHeld_MechanismDiscovery`
   verifies that Windows refuses to rename an intermediate
   ancestor while any descendant handle is open. But that
   protection only engages **after** a descendant handle exists
   — it does not close the window at enumeration start.
4. **Non-NTFS filesystems.** The NTFS kernel's directory-lock
   semantic (closed intermediate-ancestor rename while
   descendant handles are open) is not portable. On ReFS, SMB
   mounts, FAT-family, or Linux-share-mounted paths, the
   mechanism-discovery test's guarantee does not necessarily hold.

Each of these is a known limitation under the accepted
containment threat model, not a design flaw to hide. See
`investigations/R-03-tocttou-design.md` §10 for the full
rationale.

## Why this is P3 and not a release blocker

- The **adversary**: a concurrent process in the same user's
  session with write access to the evidence root. On the
  shipping configuration, the evidence root is under the user's
  own `%LOCALAPPDATA%`, so that process already has arbitrary
  read/write access to the bundles. Closing the TOCTOU window
  doesn't change the trust boundary — the adversary can simply
  overwrite the committed manifest after commit, or replace the
  bundle wholesale.
- The **threat model** is: concurrent-mutation defense for a
  cooperating-process attacker that cannot rewrite arbitrary
  bundle bytes but can swap individual nodes between inspect and
  open. That is a narrow band of the attack surface and is not
  the dominant exposure.
- The **future architecture**: the ENOCH single-authoritative-writer
  path (R-19) makes this defense moot. One writer process
  holds exclusive authority; other processes read, but cannot
  mutate between inspect and open because they do not write.

## Acceptance criteria (for a future implementation, not this
ticket's shipping obligation)

- [ ] File-swap race: `SafeBundleInventory`-equivalent refuses
      the file that was substituted into place after inspection
      and before open. Prototype A verdict is
      `RefusedReparsePoint`.
- [ ] Directory-swap race: same, for a directory becoming a
      junction. Prototype A verdict is `RefusedReparsePoint`.
- [ ] Ancestor-swap race: the walker refuses or re-validates
      when the bundle root itself is renamed during the walk.
      Prototype A verdict is `RefusedAncestorSwapped`.
- [ ] Enumeration-time race window closed via NT-level
      `NtQueryDirectoryFile` on a bundle-root handle
      (`investigations/R-03-tocttou-design.md` §3).
- [ ] Non-NTFS filesystems handled: either the walker refuses
      to operate on them, or the race is independently closed
      (e.g., by requiring a bundle-root lock file).

## Positive and negative controls

- **Positive:** the three existing static-link tests in
  `ResearchEvidenceReparsePointTests.cs` continue to pass.
- **Positive:** both prototypes' qualification scaffolds
  (`ResearchTocttouPrototypeTests.cs`) continue to pass against
  their respective race fixtures.
- **Negative:** no feature flag silently bypasses the
  concurrent-mutation guard. Regressions must fail closed.

## Regression test requirements (write before implementation)

1. File-swap race against the production walker (not a
   prototype class) — refuses the swapped-in link.
2. Directory-swap race — refuses the swapped-in junction.
3. Ancestor-swap race — refuses or re-validates.
4. Intermediate-ancestor race on a non-NTFS filesystem fixture
   (e.g., a mounted ReFS or SMB share) — explicit outcome
   documented.
5. Performance regression harness: the new walker must not
   slow down the existing happy path by more than 2× on a
   1000-file bundle.

## Dependencies

- **R-19** (ENOCH cross-process coordination) — if the
  single-authoritative-writer architecture lands, this ticket's
  scope narrows substantially; closing the TOCTOU window is
  then needed only for read-side verifiers.
- **R-03** — the static-link remediation stays owned by R-03;
  this ticket owns only the concurrent-mutation class.
- **Contract fingerprint resign + catalog classification**
  (unticketed) — a public interface change to the walker (if
  any) would require regenerating the contract fingerprint
  with Generator `--check` passing clean and the
  `catalog.json` updated. No public contract change is
  expected if the walker refactor stays behind the existing
  `SafeBundleInventory` seam.

## Verification procedure

1. Red tests 1–5 fail against the current walker (document the
   exact failure mode for each).
2. Implement the handle-based walker (Option A or Option B)
   under the existing seam.
3. Green tests 1–5 pass.
4. All existing Core + MCP tests pass.
5. Generator `--check` shows no new public surface added
   (the walker is an internal seam).
6. Independent qualification by Codex of the chosen approach
   against the threat model, with the limitations in § above
   explicitly named.

## Definition of done

- Five regression tests pass.
- The chosen walker lives inside the existing
  `SafeBundleInventory` seam (no public API expansion).
- Explicit limitations (non-NTFS, enumeration-start race if
  not closed) are recorded in the walker's own doc comment and
  in this ticket's "Explicit limitations" section marked
  "resolved where relevant".
- `.scratch/research-workbench/decisions.md` carries a one-line
  entry pointing to this ticket and the chosen approach.

## What is NOT in scope

- Rewriting the evidence integrity contract.
- Changing the TOCTOU threat model (cooperating-process
  adversary stays the ceiling).
- Any migration of the handle-based walker ahead of R-19's
  landing point. The prototypes stay internal and non-wired
  until the ENOCH broker architecture is decided.
