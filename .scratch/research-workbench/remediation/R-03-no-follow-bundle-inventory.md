# R-03: No-follow bundle inventory (shared writer/verifier policy)

**Source finding IDs.** Claude #2 (`ResearchEvidenceBundleWriter.cs:69`)
and Claude #8 (`ResearchEvidenceBundleWriter.cs:225`). ORACLE: both
**PARTIALLY CONFIRMED** · High · P0. ORACLE explicitly treats 2 and 8
as **one defect** — remediation is a single shared control, but
regression coverage must exercise both the link-kind gap and the
traversal-order gap independently.

**Confirmed root cause.**

- *Coverage gap (from #2):* writer's reparse-point scan iterates
  descendants of `bundleRoot/artifacts/` only; it never inspects
  `bundleRoot` itself, the `artifacts/` directory node, or siblings
  such as `completion.json`, `redaction.json`, and anything under
  `logs/`. The verifier's complementary check only inspects **directory**
  attributes, not **file** attributes, so a reparse-point file placed
  anywhere passes both passes.
- *Traversal-order gap (from #8):* `EnumeratePathsUnder`,
  `BuildEvidenceManifestAsync`, `WriteManifestSha256Async`,
  `ResearchEvidenceVerifier`'s pre-scan, and
  `ResearchEvidenceService`'s receipt count all use plain
  `SearchOption.AllDirectories`. .NET 11's documented behaviour is that
  `SearchOption.AllDirectories` **follows** reparse points, so a
  self-loop junction recurses before the attribute check sees it, and
  a one-level junction into a large external tree is hashed before any
  refusal.

**Not promoted.** Claude's "perpetual hang" and the exact MCP error
string in finding #8 are not verified by ORACLE and are not acceptance
criteria.

**Status.** REVIEW. The implementation and focused/full Core tests are
green, and an independent spec review found the safety behavior covered.
However, the acceptance criterion below explicitly requires
`AttributesToSkip` to include `ReparsePoint`, while the implementation
uses `AttributesToSkip = 0` and enumerates one level at a time so it can
report link nodes before refusing descent. Record and independently
approve this design adjustment before restoring VERIFIED status.

**Priority.** P0 (release gate).

**Dependencies.** R-01 (root must be trusted canonical before the
no-follow walker anchors against it). Consumed by R-02 (entry read
check) and R-14 (finalization inventory).

**Affected files (planning only — do not edit yet).**
- `src/ExHyperV.Core/Research/Runs/ResearchEvidenceBundleWriter.cs`
  (cleanup pre-scan, enumeration, hashing, publish).
- `src/ExHyperV.Core/Research/Runs/ResearchEvidenceVerifier.cs`
  (pre-scan and open path).
- `src/ExHyperV.Core/Research/Runs/ResearchEvidenceService.cs`
  (receipt count).
- `src/ExHyperV.Core/Research/Runs/ResearchCompletionStore.cs`
  (direct `completion.json` open — add file-level reparse check).
- New: small internal walker, provisionally
  `src/ExHyperV.Core/Research/Runs/SafeBundleWalker.cs`, encapsulating
  `EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip
  = FileAttributes.ReparsePoint, IgnoreInaccessible = false }` plus a
  per-entry attribute recheck before any read.

**Acceptance criteria.**

- [ ] Writer, verifier, service and completion store use **one** walker
      that enumerates directories and files with `AttributesToSkip`
      including `ReparsePoint`, and re-checks the attribute on each
      enumerated entry before touching it (defence in depth against
      TOCTOU between attribute read and open).
- [ ] The walker covers every level: bundle root node, direct
      children, `artifacts/` node itself, and all descendants.
- [ ] A reparse-point **file** at any depth is surfaced as
      `bundle.unsafeLink` from both writer and verifier.
- [ ] An attribute read that fails (`UnauthorizedAccessException`,
      `IOException`) is treated as a fail-closed refusal, not as "no
      reparse point".
- [ ] The walker is cancellable; a cancelled walk returns
      `OperationCanceledException` without touching partial state.
- [ ] Open bulk reads (`File.Open`, `FileStream` creation) upstream of
      the walker always go through a wrapper that re-asserts the
      resolved path is a descendant of the trusted root.

**Positive and negative controls.**

- **Positive:** existing junction tests
  (`Writer_RefusesToCommit_WhenArtifactsSubtreeContainsAJunction`,
  `Verifier_FlagsReparsePoint_AsIntegrityError_NotAsExtra`) continue to
  pass (currently 2/2 on this host). A normal nested tree (dir →
  subdir → file) finalizes and verifies as before.
- **Negative:** enumerator spy records **zero** descents into any
  reparse-point node across writer, verifier and completion-store code
  paths.

**Regression test requirements (write before implementation).** Each
test uses the `junctionsAvailable` host-gate pattern already in
`ResearchEvidenceReparsePointTests`; where junctions are unavailable
they go `Assert.Inconclusive` and are not counted as pass.

1. `Writer_RefusesCommit_WhenReparsePointFileAtBundleRoot` — plant a
   symlink file at `bundleRoot/completion.json` pointing at an
   attacker file. Expect `bundle.unsafeLink`; writer never opens the
   target (open spy).
2. `Writer_RefusesCommit_WhenReparsePointFileUnderLogs` — same, but at
   `bundleRoot/logs/attack.log`.
3. `Writer_RefusesCommit_WhenArtifactsDirectoryItselfIsAJunction` —
   `bundleRoot/artifacts/` is a directory junction.
4. `Writer_RefusesCommit_WhenBundleRootIsAJunction` — the whole
   `bundleRoot` is a junction. Writer refuses before any read.
5. `Writer_DoesNotDescendSelfLoopJunction_UnderArtifacts` — self-loop
   `artifacts/a` → `artifacts`; walker returns within one step,
   produces `bundle.unsafeLink`, never crosses a configurable
   max-descent sentinel.
6. `Verifier_FlagsReparsePointFileAtBundleRoot_AsIntegrityError`.
7. `Verifier_FlagsReparsePointFileUnderBundleArbitraryPath_AsIntegrityError`
   — equivalent to #6 but for a file directly listed in a manifest row
   (composes with R-02).
8. `CompletionStore_RefusesOpen_WhenCompletionJsonIsAReparsePointFile`.
9. **Negative control:** `Writer_AcceptsNormalDeepTree_WithoutReparsePoints`
   — a 3-level normal tree commits successfully.

**Verification procedure.**

1. Write tests 1–9 red. Confirm tests 1–8 fail on current head and
   test 9 passes.
2. Introduce the shared walker, migrate writer/verifier/service/store
   over. Each becomes green.
3. Full Core suite totals must not regress; `ResearchEvidenceReparsePointTests`
   stays 2/2 passed, 0 skipped on this host.
4. Review `DOTNET` reference behaviour change is a comment in the
   walker explaining the `AttributesToSkip` contract.

**Definition of done.**

- Nine new tests pass (or Inconclusive-skipped on hosts without
  junction capability; skips are **not** counted as pass).
- One shared walker, used in four places.
- `bundle.unsafeLink` is a registered diagnostic label (it already
  is).
- Checkpoint and diagnostic fix preserved.
