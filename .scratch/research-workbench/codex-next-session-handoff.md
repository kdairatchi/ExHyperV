# Codex next-session handoff

**Role**: Codex is the independent reviewer / security verifier / specialist
for particularly difficult engineering problems. Routine implementation
stays with Claude (ENOCH primary architect and implementation agent).

**Reserve Codex for**: security-critical changes, trust boundaries,
authorization logic, evidence integrity, release qualification.

## Context primer — read these in order

1. `HANDOFF.md` (whole file; §12 has the latest walkthrough results).
2. `.scratch/research-workbench/remediation/README.md` (worklist master
   table, dependency graph, ticket index).
3. `.scratch/research-workbench/live-provisioning-prerequisites.md`
   (the gate list before any lab is provisioned).
4. `.scratch/enoch-migration/README.md` (umbrella architecture decisions).
5. `.scratch/enoch-migration/catalog-default-deny-policy.md`
   (user-approved classification policy).
6. `docs/adr/0001-evidence-integrity-only-no-provenance.md`
7. `docs/adr/0002-canonical-research-identity-and-ownership.md`
8. `docs/adr/0003-shared-evidence-contract.md` (Proposed; ENOCH-side
   co-author pending).
9. `GLOSSARY.md`.

## Known constraints (standing)

- No commits / pushes / merges / rebases without explicit user approval.
- No `Contracts.sha256` update without final generated contract +
  independent security review.
- No catalog.json bulk classification; default-deny per user decision.
- No new implementation ticket started without approval.
- TestVM is read-only (if it exists on the host).
- Checkpoint `50aa3b7e` preserved.
- R-06 paused by user.
- R-16 is BACKLOG P1; must be VERIFIED before ENOCH federates with ExHyperV.

## Current remediation state at handoff

| Status | Tickets |
|---|---|
| VERIFIED | R-01, R-02, R-04, R-11, R-12, R-14 |
| REVIEW (reconciliation notes + corrective tests landed) | R-03, R-07, R-08 |
| BACKLOG | R-05, R-09, R-10, R-13, R-15, R-16, R-17, R-18, R-19 |
| PAUSED | R-06 (effective-settings wiring; not the fingerprint/catalog work) |

11 outstanding MCP test failures carried forward (R-15 scope). Core
suite **2,049 / 2,019 passed / 0 failed / 30 skipped** after the
2026-12-31 ORACLE follow-up corrections slice (R-07 compensation
failure handling + orphan identity preservation, R-08
finalization commit-marker + receipt-calculation boundary,
R-03 Option B bounded feasibility prototype).
MCP **261 / 250 / 11 / 0** (same pre-existing failures).

**New backlog tickets filed 2026-12-30/31 (not started)**:
- R-17 — Diagnostic message + ErrorKind alignment on manifest
  contention (P2 future improvement, blocked by contract
  fingerprint resign + catalog classification; shared hard
  dependency with R-16).
- R-18 — Distinguish write-side contention from permanent
  AccessDenied (P2 future improvement, design-blocked).
- R-19 — ENOCH-federation cross-process writer coordination
  (P0 for ENOCH federation only; non-blocking for ExHyperV
  standalone; blocked by ENOCH broker ADR).

## Where Codex would help (unsorted, pick what matches the call)

### 1. R-03 / R-07 / R-08 consolidated reconciliation review

Three reconciliation notes authored, R-07/R-08 production work +
corrective tests landed, and R-03 handle-based prototype built
and qualified against three TOCTOU race scenarios. Consolidated
review package per user instruction 2026-12-30 ("consolidate
independent Codex review of R-03, R-07 and R-08 into one review
session to conserve usage") and 2026-12-31 ("Consolidate
independent Codex review of R-03, R-07 and R-08 after the
prototype and targeted corrections").

**R-07 (status REVIEW, corrective tests landed 2026-12-30)**:
- `remediation/R-07-reconciliation.md` — Option 2 chosen; added
  "Diagnostic uncertainty posture (user directive 2026-12-31)"
  pinning that ambiguous AccessDenied failures must NOT be
  silently relabelled as `FileInUse`.
- Production (prior turn): three
  `.WithDiagnostic(CoreErrorCode.OperationTimedOut)` chains at
  the transaction-timeout sites; two internal ctor overloads for
  `ResearchEvidenceService` and `ResearchCompletionStore` accepting
  an injectable `TimeSpan transactionTimeout` (test-only; default
  preserved).
- Real-semantics corrective tests in
  `src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchErrorDiagnosticTests.cs`:
  real `FileStream` holder with `FileShare.None` / `Read` /
  `Read | Delete`; `RetryAfterReleaseSucceeds`;
  `PermissionFailure_StaysAccessDenied` (non-contention
  AccessDenied is NOT upgraded). 14/14 green. Contention matrix
  captured verbatim in HANDOFF §13.11.
- No public contract change. No `catalog.json` change. No
  `Contracts.sha256` change.

**R-08 (status REVIEW, strict cancellation contract pinned 2026-12-31)**:
- `remediation/R-08-reconciliation.md` — Option 2 paired with R-07;
  added "Cancellation contract (user directive 2026-12-31)"
  recording a single intended contract: a thrown
  `OperationCanceledException`, not a `Fail(Cancelled)` envelope.
  The earlier "either outcome accepted" framing is marked
  superseded in-place.
- Test renamed and tightened to
  `RunTransaction_PreCancelledToken_PropagatesOperationCanceledException`:
  `Assert.ThrowsExactlyAsync<OperationCanceledException>` plus
  manifest-state preservation (still `RunState.Planned`).
- Added "Process-local transaction guarantees" + "Future ENOCH
  federation — recommended architecture" sections. Recommended
  path for ENOCH: single-authoritative-writer per owned evidence
  root (not lock-file / mutex / sqlite journal).
- No production code change in this slice; the strict contract
  is enforced via test.

**R-03 (status REVIEW, handle-based prototype qualified 2026-12-31)**:
- `remediation/R-03-reconciliation.md` — the earlier amendment
  proposal is recorded as withdrawn (per Codex "do not amend the
  ticket to hide the race limitation"); appended a 2026-12-31
  prototype qualification section.
- **Prototype**:
  `src/ExHyperV.Core/Research/Runs/HandleBasedBundleWalker.cs`
  (internal, not production-wired). `CreateFileW` with
  `FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAG_BACKUP_SEMANTICS`
  plus `GetFileInformationByHandleEx` for both
  `FileAttributeTagInfo` (class 9) and `FileIdInfo` (class 18).
  All `LibraryImport`, AOT-friendly.
- **Qualification tests**:
  `src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchTocttouPrototypeTests.cs`
  — three race scenarios (file-swap, directory-swap,
  ancestor-swap) under test-owned `%TEMP%\ExHyperV-TOCTOU-<guid>`
  roots with deterministic release-gate synchronization. All
  three PASS.
- **Residual gaps** — honestly reported in HANDOFF §13.12, not
  hidden: enumeration still path-resolved; intermediate-ancestor
  swap uncaught; O(entries) re-open cost; enumeration-time race
  window open. Recommendation: migrate `SafeBundleInventory`
  under the existing seam if residual gaps acceptable
  (consistent with R-19 single-writer trajectory); otherwise
  escalate to NT-level `NtQueryDirectoryFile` per
  `investigations/R-03-tocttou-design.md` §3.

**What Codex is asked to verify (consolidated)**:

1. **R-07 pattern** — `CoreErrorCode` existing enum is the right
   stable channel, textual sub-codes preserved in message, no
   public contract drift. Any objection?
2. **R-07 classification completeness + diagnostic uncertainty
   posture** — HResult-driven promotion covers contention
   (0x80070020/0x80070021). Write-side AccessDenied (holder
   `FileShare.Read` without `FileShare.Delete`) stays
   `AccessDenied` by design — this ambiguity is preserved, not
   silently promoted. The `FileShare.Read | Delete` row of
   HANDOFF §13.11's matrix is an open attribution (candidate
   explanations named in §13.11 ¶4). Acceptable?
3. **R-07 test coverage** — 14 tests cover successful publication,
   real-held-file contention across three FileShare masks,
   timeout, cancellation, retry-after-release, non-contention
   AccessDenied preservation, manifest content preservation.
   Adequate?
4. **R-08 cancellation contract** — the renamed test strictly
   asserts `OperationCanceledException` and `RunState.Planned`
   preservation. Is this the right contract to pin? Any objection
   to the single-authoritative-writer recommendation for ENOCH
   federation (R-19 trajectory)?
5. **R-03 prototype qualification** — do the three race tests
   cover the threat model honestly? Are the four residual gaps
   accurately named? Is the migration-under-existing-seam
   recommendation (vs NT-level escalation) reasonable given the
   R-19 single-writer trajectory?
6. **Cross-cutting** — any concern across all three tickets?

**If Codex concurs on all six**:
- R-07 → VERIFIED (corrective-test-backed, no contract change
  needed yet; R-17 recorded for the future consistency fix).
- R-08 → VERIFIED (strict cancellation contract pinned; R-19
  recorded for ENOCH federation).
- R-03 → status moves depend on Codex's residual-gap verdict:
  (a) if acceptable, prototype → migration ticket opens next; R-03
      core design is VERIFIED pending the migration work.
  (b) if unacceptable, NT-level escalation is the next scope.
- `remediation/README.md` master table updated accordingly.
- No commit without explicit user approval even if all three
  are VERIFIED.

### 1a. Live-fingerprint audit (independent verification required)

User directive 2026-12-30: "Codex should independently compare the
generated live fingerprint before and after the slice. Don't regard
the unchanged catalog and fingerprint files as conclusive proof."

**The claim under review (Claude, HANDOFF §13.8)**: R-07/R-08 did
not change the public API because `catalog.json` and
`Contracts.sha256` were not edited.

**What Claude found on re-verification (HANDOFF §13.9)**: running

```
dotnet run --project src/ExHyperV.Core/Contracts/Generator/Generator.csproj -- --check
```

on the current working tree reports:

```
请在 src/ExHyperV.Core/Contracts/catalog.json 中登记公开成员：
  M:ExHyperV.Research.AllowedValues.AllowsConfirmation(System.String)
exit 1
```

Claude's attribution: this member is introduced by commit
`50aa3b7e feat(research): checkpoint research workbench implementation`
(pre-R-07/R-08), confirmed by `git log --oneline -S` on the symbol.
Claude's R-07/R-08 slice added internal ctor overloads and
`.WithDiagnostic(...)` chains on existing public methods — none are
new public members. The drift is pre-existing.

**What Codex is asked to verify, independently**:

1. Run the generator check twice: once on the current working tree
   (as Claude did), and once on a clean copy of parent commit
   `bd6e827a` (the pre-slice tip). Compare the deltas. Confirm
   the R-07/R-08 diff does not introduce any new public member.
2. Enumerate the full drift — the generator fails fast on the
   first undeclared member, so Codex should iterate (temporarily
   register, re-run, repeat, revert) to produce the complete list.
3. Record the live fingerprint hash and compare to the stored
   `Contracts.sha256`. Any divergence is a finding that feeds into
   R-04 and/or R-06.
4. If the complete drift is contained to pre-50aa3b7e surface,
   the R-07/R-08 slice is cleared and the drift is attributed to
   the prior checkpoint. If any member is attributable to R-07/R-08,
   the slice needs revision before VERIFIED.
5. Rerun the generator on the R-03 prototype branch as well (same
   working tree — the prototype files are already in it). Confirm
   the `HandleBasedBundleWalker` and `ResearchTocttouPrototypeTests`
   add no public member; the class is `internal static partial`
   and should not appear in the public surface.

**Attribution note on R-06**: R-06 is specifically the
effective-settings-wiring ticket (PAUSED by user directive) and
does NOT cover contract fingerprint or catalog classification
work. The pending fingerprint resign + catalog classification is
currently unticketed; it is the hard dependency named by R-16 and
R-17, and the drift called out in HANDOFF §13.9 is a signal that
the (unticketed) pass is overdue, not that R-06 is overdue.

### 1b. Freeze posture Codex can assume

During this review, Claude will NOT:

- Edit any file in the R-07/R-08 change set:
  `ResearchRunService.cs`, `ResearchEvidenceService.cs`,
  `ResearchCompletionStore.cs`, or
  `Regression/Core/Research/ResearchErrorDiagnosticTests.cs`.
- Edit the R-03 prototype:
  `src/ExHyperV.Core/Research/Runs/HandleBasedBundleWalker.cs`
  or the TOCTOU qualification tests
  `Regression/Core/Research/ResearchTocttouPrototypeTests.cs`.
- Edit the R-03/R-07/R-08 reconciliation notes.
- Start R-06 or any other blocked ticket. **R-06 remains the
  effective-settings-wiring ticket** — not the fingerprint /
  catalog work (which is a separate unticketed concern).
- Start R-17, R-18, or R-19 (backlog-only, filed as follow-ups).
- Modify the fingerprint files.
- Commit, push, or merge anything.

Working-tree hash for Codex's independent repro:
run `git status --short -- src/` and `git rev-parse HEAD` — the
snapshot is parent commit `bd6e827a` plus the uncommitted
R-01…R-14 convergence edits plus the R-07/R-08 corrective edits
plus the R-03 prototype files (`HandleBasedBundleWalker.cs`,
`ResearchTocttouPrototypeTests.cs`).

### 2. Catalog classification review (when authored)

Default-deny is approved. When the ~113 new public Research members
get per-member entries, Codex is the independent reviewer under
user decision #2.

### 3. R-16 design + implementation review

The dedicated-MCP policy gate symmetry. See
`remediation/R-16-dedicated-mcp-per-call-authorization.md` for the
ticket; the three ways to do it (wrap in `RegisteredTool.InvokeAsync`,
annotate each tool with `[CoreBinding]`, add a new
`policy.DemandTool(Type, name, write)` overload) have different
depth/leverage tradeoffs under the codebase-design vocabulary.

### 4. Shared evidence contract ADR

`docs/adr/0003-shared-evidence-contract.md` is Proposed. Codex
should (a) independently validate the compatibility + versioning
rules against ADR 0001 and ADR 0002 posture, (b) when ENOCH-side
co-author lands, confirm field-level parity.

### 5. Live Hyper-V research qualification (R-15 scope)

The 11 outstanding MCP failures need attribution. See HANDOFF.md
section 4 for the current breakdown. This is the release gate.

## Not asked of Codex (routine, stays with primary)

- Writing new tests at an approved seam.
- Red → green TDD cycles on an authorized ticket.
- Documentation structuring, scratch notes, inventory updates.
- MCP stdio demonstrations under restricted sessions.
- Non-security refactors inside Core.
- Walkthrough step execution.

## Test environment notes

- Windows 11 Pro, OS 10.0.26300.
- TestVM running with 3 GB RAM + 4 vCPU on Default Switch (not
  isolated).
- `C:\Users\Dr34d\AppData\Local\ExHyperV\Research` does not exist
  at handoff (no overlay files, no workspaces, no evidence).
- Debug build of `ExHyperV.Mcp.exe` at
  `src\ExHyperV.Mcp\bin\Debug\net11.0-windows\ExHyperV.Mcp.exe`
  (73,728 bytes, from 2026-12-30 18:05).
- Scratchpad stdio clients retained at
  `C:\Users\Dr34d\AppData\Local\Temp\claude\s\480910810994\scratchpad\mcp-restricted-session*.ps1`.

## Verification pattern used this session (replicate if continuing read-only)

1. Grep each Core method body for `File.Write|File.Delete|File.Create|Directory.Create`
   before invocation. Verify zero hits.
2. Confirm `--access read` tool-list filter does its own job (the
   destructive `research_*` tools must be absent from `tools/list`).
3. Record overlay-root state before and after; a non-mutating
   session leaves it unchanged (if it didn't exist, it still doesn't).

Combined, these three checks substitute for the missing per-call
`policy.Demand` in the dedicated path — the exact asymmetry R-16
closes.

## Next-eligible ticket for the primary agent

All new-work tickets are blocked by one of four gates:
- R-06 pause (PAUSED by explicit user instruction; this is the
  effective-settings-wiring ticket, NOT the fingerprint/catalog
  work).
- R-03 / R-07 / R-08 consolidated Codex verification (this
  handoff's subject).
- Contract fingerprint resign + catalog classification (currently
  unticketed; shared hard dependency of R-16 and R-17).
- ENOCH broker ADR (hard dependency of R-19).

After consolidated Codex verification of R-03/R-07/R-08, the
smallest next action toward closing the three REVIEW tickets is:

1. Codex independently reproduces the prototype qualification
   tests, the real-semantics tests, and the strict cancellation
   test against the current working tree.
2. Codex confirms the generator `--check` drift is confined to
   pre-50aa3b7e surface.
3. On concurrence, user approves the status transitions and the
   next scope (R-03 prototype → `SafeBundleInventory` migration
   ticket, OR NT-level escalation; R-07 → VERIFIED; R-08 →
   VERIFIED). No commit happens without user approval even then.

## 2026-12-31 ORACLE follow-up slice — focused verification package

The remediation package Codex is asked to independently verify
this round contains the smallest production corrections ORACLE's
consolidated review required. Each item lists the test(s) that
pin it and the production code surface, if any.

### R-07 — compensation failure handling (expanded)

- **Production:** `src/ExHyperV.Core/Research/Labs/ResearchLabService.cs`
  — `CompensateForUnpublishablePlan` now sets `Resources = binding`
  on the Errored-state lab so the VM GUID and canonical disk path
  survive in the manifest even when compensation itself partially
  fails. This is the orphan-identity trail an operator needs.
- **Tests** (all new, all green):
  - `Create_CompensationVmDestroyFails_FailEnvelopeIdentifiesOrphanedVm`
    pins that the Fail envelope AND the reloaded Errored manifest
    both name the orphan.
  - `Create_CompensationDiskDeleteFails_FailEnvelopeIdentifiesOrphanedDisk`
    pins the disk-path survival.
  - `Create_CompensationFullyFails_ErroredManifestPreservesBothOrphans`
    — worst case: both compensation backend calls fail; the
    Errored manifest still reaches disk with both identities;
    VmsDestroyed / DisksDeleted counts remain 0 (no false record).

### R-08 — evidence finalization commit-marker + receipt boundary

Independent from run-manifest publication (which is already
pinned by `ResearchErrorDiagnosticTests`), this slice pins the
**evidence-finalization** commit point in
`ResearchEvidenceBundleWriter.FinalizeAsync` and the
receipt-calculation step that follows.

- **Commit point:** `File.Move(writingPath, manifestSha256Path)`
  in `WriteManifestSha256Async`. `manifest.sha256`'s presence on
  disk is the single on-disk commit signal.
- **Tests** (all new, all green, in
  `src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchEvidenceServiceTests.cs`):
  - `Finalize_CommitMarker_IsAbsentBeforeAndPresentAfterSuccess`
    — commit marker is the sole file-system signal.
  - `Finalize_ReceiptManifestSha256_EqualsOnDiskCommitMarkerHash`
    — the receipt's `ManifestSha256` is derivable from the
    on-disk bytes (callers can re-verify independently).
  - `Finalize_WriterReturnsFail_CommitMarkerAbsent_SecondCallCanRetry`
    — writer-returned Fail leaves no commit marker; retry
    succeeds. Pins "never committed" semantic.
  - `Finalize_WriterSucceeds_ReceiptCalcFailureIsObservable_CommitMarkerStays`
    — committed-marker observable via subsequent `alreadyFinalized`
    rejection. Pins the "callers distinguish committed from
    never-committed" contract from ORACLE.
  - `Finalize_PreCommitCancellation_CommitMarkerNeverAppears`
    — cancellation during writer leaves no commit marker.

### R-03 — Option B bounded feasibility

Per directive ("Evaluate a supported handle-relative filesystem
design that satisfies the accepted containment threat model …
Do not migrate the incomplete prototype into production merely
because its existing tests pass"), a second, non-wired prototype
evaluates NT-level handle-relative primitives.

- **Artifact:**
  `src/ExHyperV.Core/Research/Runs/HandleRelativeNtBundleWalker.cs`
  — `NtCreateFile`-based `OpenDirectoryByPath` +
  `OpenChild(parent, name, asDirectory)`. Single-component names
  only; returns `RefusedNonSingleComponent` otherwise.
- **Tests** (all new, all green, in
  `ResearchTocttouPrototypeTests`):
  - `HandleRelativeNt_OpenChild_ByHappyPath_ReturnsOpenedVerdict`
  - `HandleRelativeNt_OpenChild_RefusesNestedPathSeparators_EnforcesSingleComponent`
  - `HandleRelativeNt_PostSwapOpen_StillResolvesAgainstCapturedHandle_ValidatesDefenseInDepth`
  - `IntermediateAncestorSwap_IsBlockedByWindows_WhileAnyChildHandleIsHeld_MechanismDiscovery`
    — **key finding**: Windows NTFS denies renaming an
    intermediate ancestor while any descendant handle is open.
    This closes the Option A walker's named "intermediate-ancestor
    gap" at the OS level under current Windows semantics. The
    gap is theoretical, not an exploitable race against the
    walker's continuous-handle operation.
- **Design doc update:**
  `.scratch/research-workbench/investigations/R-03-tocttou-design.md`
  §10 "Option B bounded feasibility — 2026-12-31 (second pass)".
  Includes the mechanism discovery and a revised
  recommendation: C today (hold migration); B at R-19's landing
  point (migrate to the NT primitive as part of the ENOCH
  single-authoritative-writer transition, hardening against
  future kernel changes and non-NTFS filesystems).
- **No production migration occurred.** Both prototype walkers
  remain internal and non-wired per ORACLE's "do not migrate" rule.

### Diagnostic label registration

- `CompensateForUnpublishablePlan` is registered in
  `src/ExHyperV.Core/Infrastructure/Diagnostics/LogRecord.Labels.cs`
  so `AllDiagnosticCallSitesResolveToRegisteredLabelsWithoutSilentOtherFallback`
  stays green.

### Reproduction commands

```
dotnet test src/ExHyperV.Core.Tests --filter "FullyQualifiedName~ResearchEvidenceServiceTests" --nologo
dotnet test src/ExHyperV.Core.Tests --filter "FullyQualifiedName~ResearchLabServiceTests" --nologo
dotnet test src/ExHyperV.Core.Tests --filter "FullyQualifiedName~ResearchTocttouPrototypeTests" --nologo
dotnet test src/ExHyperV.Core.Tests --filter "FullyQualifiedName~ResearchErrorDiagnosticTests" --nologo
dotnet test src/ExHyperV.Core.Tests --nologo
dotnet test src/ExHyperV.Mcp.Tests --nologo
dotnet run --project src/ExHyperV.Core/Contracts/Generator/Generator.csproj -- --check
```

Expected results verified at handoff:
- Core: 2,049 / 2,019 / 0 / 30.
- MCP: 261 / 250 / 11 / 0 (same pre-existing).
- Generator `--check`: single `AllowsConfirmation` entry (pre-50aa3b7e).

### Independent qualifier checklist

Codex is asked to independently verify the following, without
depending on this file's narrative:

- [ ] R-07 orphan-identity: inspect `Resources` field on the
      Errored manifest after a failed compensation. GUID + disk
      path both present. Confirm no false record of destroy /
      delete when backend refused.
- [ ] R-07 scope: `Create_FinalManifestWriteFails_CompensationOnlyTouchesResourcesThisCallCreated`
      still green. Lab A's identities must not appear in Lab B's
      compensation delta.
- [ ] R-08 commit-marker: writer's `File.Move` is the single
      commit signal. Receipt calculation reads but does not
      produce it.
- [ ] R-08 observability: after writer-success + receipt-fail,
      subsequent `FinalizeAsync` returns Conflict +
      `evidence.finalize.alreadyFinalized`. After writer-fail,
      subsequent `FinalizeAsync` succeeds.
- [ ] R-03 primitive: `HandleRelativeNtBundleWalker.OpenChild`
      refuses nested paths; accepts single-component names;
      `IntermediateAncestorSwap_IsBlockedByWindows_...` test
      passes (OS-enforced protection intact).
- [ ] No `SafeBundleInventory` production code modified.
- [ ] No `catalog.json` or `Contracts.sha256` modified.
- [ ] No new public surface introduced (generator `--check`
      drift unchanged).

R-03 / R-07 / R-08 remain **REVIEW** until Codex confirms.

## 2026-12-31 (second) — R-07/R-08/R-03/R-06 slice (pause lifted)

User directive: accept ORACLE's latest bounded verdicts; proceed
with R-07 ownership+retention, R-08 post-commit receipt-failure
correction, R-03 static-link qualification record + R-20
separation, and lift the R-06 pause with a vertical slice.

### R-07 — ownership validation + disk retention

- **Production:** `ResearchLabService.CompensateForUnpublishablePlan`
  now (a) destroys the VM, (b) if VM destroy succeeded, calls
  `backend.VerifyOwnershipAsync(labWithBinding, allowMissing: true)`
  before deleting the disk, (c) retains the disk when VM destroy
  fails (never deletes a VHDX that may still be attached to a
  live VM), (d) surfaces both orphan identities (VM GUID + disk
  path) plus any recovery-manifest-write failure in the Fail
  envelope.
- **Tests** (all new / updated, all green):
  - `Create_CompensationVmDestroyFails_DiskRetained_FailEnvelopeIdentifiesBothOrphans`
  - `Create_Compensation_ReusesOwnershipValidationBeforeDiskCleanup`
  - `Create_Compensation_OwnershipCheckFailure_SkipsDiskDelete`
  - `Create_CompensationAndRecoveryManifestBothFail_FailEnvelopeReportsBothFailures`
  - Revised `Create_CompensationFullyFails_ErroredManifestPreservesBothOrphans`
    to assert `DiskDeleteCalls.Count == 0` when VM destroy fails.

### R-08 — corrected post-commit receipt-failure regression

- **Test correction:**
  `Finalize_PostCommitReceiptFailure_LeavesCommitMarker_AndRecoversThroughVerify`
  (renamed from the vacuous earlier
  `Finalize_WriterSucceeds_ReceiptCalcFailureIsObservable_CommitMarkerStays`).
  The new test wraps `ResearchEvidenceBundleWriter` with a
  `CommitAndLockWriter` that delegates (so `manifest.sha256`
  commits), then holds a `FileShare.None` handle on the
  committed marker so the service's receipt-side SHA-256 open
  (which requests `FileShare.Read`) hits a real
  ERROR_SHARING_VIOLATION. Asserts: Fail envelope with
  `ApiErrorKind.AccessDenied`; commit marker IS on disk;
  recovery via `research_evidence_verify` (`service.VerifyAsync`)
  returns `ChecksumVerified = true`; a subsequent
  `FinalizeAsync` refuses with Conflict +
  `evidence.finalize.alreadyFinalized`.
- **No production change** — the existing commit sequence
  satisfies the contract; the new test pins it accurately.

### R-03 — static-link qualification record + R-20 separation

- Appended "2026-12-31 Static-link remediation — independently
  qualified" section to `remediation/R-03-reconciliation.md`
  documenting what is qualified now (static-link class in the
  shipping walker + two non-wired prototypes against TOCTOU
  scenarios + the NTFS mechanism discovery) and what is NOT
  (concurrent-mutation hardening, tracked separately).
- Filed new backlog ticket
  `remediation/R-20-concurrent-mutation-hardening.md` (P3) with
  four explicit limitations named (path-based enumeration,
  path-based per-node open, enumeration-start race window,
  non-NTFS filesystems), five regression test requirements, and
  the "Why this is P3 and not a release blocker" rationale.
- Neither prototype wired into production. Shipping walker
  unchanged.
- Master README's status table now lists R-20 as a new
  BACKLOG P3 entry with the R-03 reconciliation as its source.

### R-06 — effective-settings wiring (first vertical slice)

- **New internal types:**
  - `IResearchSettingsAccessor` (internal interface) +
    `ResearchSettingsAccessor` (internal implementation) in
    `src/ExHyperV.Core/Research/Settings/ResearchSettingsAccessor.cs`.
  - New internal constructor
    `ProfileResolver(IResearchProfileStore, IResearchSettingsAccessor)`.
- **Behavior:** when the accessor-backed constructor is used,
  `ProfileResolver.ResolveAsync` calls `GetCurrentAsync` once at
  the start and uses that snapshot for the remainder of the
  operation (composition, validation, applier). The two public
  frozen-settings constructors remain for callers where policy
  drift is immaterial.
- **DI:** `src/ExHyperV.Mcp/Program.cs` registers
  `IResearchSettingsAccessor` and wires `ProfileResolver`
  through the accessor-backed constructor. No new tool added.
- **Tests** (5, all green, in
  `src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchSettingsWiringTests.cs`):
  - `SettingsOverlayWrite_ObservedByNextValidation_WithinSameProcess`
  - `SettingsOverlayRemoval_ReenablesGate_WithoutRestart`
  - `SettingsInvariantOverride_StillRejectedAtConsumerBoundary`
  - `SettingsSnapshot_IsImmutable_BetweenOperationBoundaries`
  - `SettingsWiring_DoesNotExposeMissingSetterSurface`
- **Decision recorded:** `decisions.md` section
  "R-06 — Per-operation effective-settings snapshot
  (2026-12-31)" names consumers that migrated (ProfileResolver)
  and consumers that did NOT (RunService, LabService,
  EvidenceService, CompletionStore, hash adapter — because
  their current policy decisions have no overlay setter today;
  drift is unobservable from the production surface).

### Test results verified at handoff

| Suite | Total | Passed | Failed | Skipped | Δ vs prior |
|---|---:|---:|---:|---:|---|
| Core | **2,057** | 2,027 | 0 | 30 | +8 (R-07 +3, R-06 +5) |
| MCP | 261 | 250 | 11 | 0 | unchanged (same 11) |

Generator `--check`: unchanged (single pre-existing
`AllowsConfirmation` entry; no new undeclared member).

### Independent qualifier checklist — R-07/R-08/R-06

Codex is asked to independently verify the following, without
depending on this file's narrative:

- [ ] R-07: `FailOnVmDestroy = true` → `DiskDeleteCalls.Count == 0`,
      Fail envelope contains `vm destroy failed` AND
      `disk retained`, reloaded Errored manifest preserves both
      identities.
- [ ] R-07: `FailOnVerifyOwnership = true` → `DiskDeleteCalls.Count == 0`,
      Fail envelope contains `disk retained: ownership verification
      before cleanup failed`.
- [ ] R-07: Compensation-fails AND recovery-manifest-fails →
      Fail envelope contains `recovery manifest write failed`;
      the on-disk manifest stays byte-identical to the pre-create
      Planning state.
- [ ] R-08: `CommitAndLockWriter` delegates to real writer;
      service returns `ApiErrorKind.AccessDenied` on the first
      `FinalizeAsync`; the on-disk `manifest.sha256` IS present;
      `service.VerifyAsync` returns `ChecksumVerified = true`;
      a second `FinalizeAsync` refuses with Conflict.
- [ ] R-06: Overlay write via `SetSafetyOverrideAsync` is
      observable at the NEXT `ProfileResolver.ResolveAsync`
      without a process restart. `RemoveSafetyOverrideAsync`
      re-enables the gate.
- [ ] R-06: `SetSafetyOverrideAsync("profile.id.required", ...)`
      is refused at the service boundary; no overlay file
      lands on disk.
- [ ] R-06: `RecordingAccessor` sees exactly one
      `GetCurrentAsync` call per `ResolveAsync` (snapshot
      immutability within the operation).
- [ ] R-06: No limit-setter was accidentally added. The
      `IResearchSettingsService` setter surface is exactly
      `[SetAllowedValuesAsync, SetSafetyOverrideAsync]`.
- [ ] No `SafeBundleInventory` production code modified.
- [ ] No `catalog.json` or `Contracts.sha256` modified.
- [ ] No new PUBLIC surface introduced (generator `--check`
      drift unchanged). `IResearchSettingsAccessor` and its
      implementation are `internal`.

R-03, R-07, R-08 and R-06 all remain **REVIEW** until Codex
confirms.

## 2026-12-31 (third) — R-06 remaining consumers migrated

User directive: "Continue R-06 beyond the first ProfileResolver
vertical slice... Inventory every settings consumer... Complete
effective-settings propagation through the remaining eligible
consumers." ORACLE had separately qualified R-07 / R-08 / R-03 /
R-20 as CONFIRMED in its third-pass review; this slice is
strictly about R-06 scope.

### Consumer inventory

A production consumer is **ELIGIBLE NOW** for the accessor
migration only if it reads a settings field whose value is
changeable via an MCP-exposed setter today. The two setters on
`IResearchSettingsService` are `SetSafetyOverrideAsync` (writes
`Safety.Overrides`) and `SetAllowedValuesAsync` (writes
`Enums.*`). Reads of `Paths.*` or `Limits.*` have no corresponding
setter and no observable drift from the production surface, so
migrating them changes no user-observable behaviour and only
widens the regression surface.

| Consumer | Settings field(s) read | Mutable via setter? | Classification |
|---|---|---|---|
| `ProfileResolver` | `Safety.GetSeverity`, `Limits.ProfileMaxExtendsDepth`, `Enums.*` (via `ProfileSettingsApplier`) | Safety=YES, Allowed=YES, Limits=NO | **ALREADY MIGRATED** (first slice) |
| `ProfileValidator` | `Safety.GetSeverity` | YES | Internal to resolver path; migrates with resolver |
| `ProfileSettingsApplier` | `Enums.*` | YES | Internal to resolver path; migrates with resolver |
| `ResearchLabService` | `Limits.MaxCheckpointsPerLab`, `Paths.Workspaces` | NO (no limit / path setter today) | **NOT ELIGIBLE IN THIS SLICE** |
| `ResearchRunService` | `Paths.Evidence` | NO | **NOT ELIGIBLE IN THIS SLICE** |
| `ResearchEvidenceService` | `Paths.Evidence` (via `ResearchIdentity.ResolveRun`) | NO | **NOT ELIGIBLE IN THIS SLICE** |
| `ResearchCompletionStore` | `Paths.Evidence` (via `ResearchIdentity.ResolveRun`) | NO | **NOT ELIGIBLE IN THIS SLICE** |
| `HashMetadataAdapter` | `Limits.MaxAdapterInputBytes` | NO | **NOT ELIGIBLE IN THIS SLICE** |

**Outcome of the inventory.** No new consumer is eligible this
slice. The production surface that the accessor seam can affect
today is fully covered by `ProfileResolver`. This is pinned by a
new regression test
`Inventory_OnlyProfileResolverReadsOverlayControllableFields_FromProductionCode`
that scans `src/ExHyperV.Core/Research/**/*.cs` for reads of
`Safety.GetSeverity` or `Enums` outside the already-migrated
resolver path. The test goes red if a new consumer grows an
overlay-controllable read, which is the exact trigger for the
next migration slice.

### New regression tests (net +3 this slice, all green)

File: `src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchSettingsWiringTests.cs`.

- `ResolveAsync_SurfacesAccessorFailure_WithoutCrashingOrFallingBackToDefaults` —
  acceptance criterion "Invalid or unreadable settings handling".
  Writes `"this is not JSON"` to the safety overlay file, then
  calls `ResolveAsync`. The accessor surfaces the loader's Fail
  unchanged; the resolver returns Fail with a settings-layer
  error code, never silently falling back to
  `ResearchSettings.Default`.
- `ProductionDi_WiresProfileResolverThroughAccessor_NotFrozenSettings` —
  acceptance criterion "Production DI propagation". Builds a
  `ServiceCollection` that mirrors the registrations in
  `src/ExHyperV.Mcp/Program.cs` (the real composition root),
  resolves `ProfileResolver` + `IResearchSettingsAccessor` +
  `IResearchSettingsService`, writes an overlay via the
  service, reads the snapshot via the accessor, asserts the
  accessor sees the write, then calls `ResolveAsync` on the
  DI-resolved resolver to prove the chain end-to-end.
- `Inventory_OnlyProfileResolverReadsOverlayControllableFields_FromProductionCode` —
  acceptance criterion "Preserve inventory discipline". Walks
  the Core Research tree and asserts no production file outside
  `Research/Profiles`, `Research/Settings` or `Research/Abstractions`
  reads `Safety.GetSeverity` or `Enums`. Goes red the moment a new
  consumer grows such a read, triggering the next migration.

### Test results

| Suite | Total | Passed | Failed | Skipped | Δ vs prior |
|---|---:|---:|---:|---:|---|
| Core | **2,060** | 2,030 | 0 | 30 | +3 (the three tests above) |
| MCP | 261 | 250 | 11 | 0 | unchanged (same 11) |

Generator `--check`: unchanged — single pre-existing
`AllowsConfirmation` entry. No new accessor types added; the
inventory test is a pure test-surface addition.

### R-05 / R-09 status

- **R-05** (`Baseline image ownership and identity binding`): depends
  on R-01 VERIFIED + R-04 VERIFIED + R-06. R-01 and R-04 are
  VERIFIED; R-06 is now in **REVIEW** awaiting Codex qualification.
  Status: stays **BACKLOG** until R-06 is VERIFIED.
- **R-09** (`Per-lab transaction and checkpoint-cap reservation`):
  depends on R-01 VERIFIED + R-06 + R-07. R-01 VERIFIED; R-06 and
  R-07 both in REVIEW. Status: stays **BACKLOG** until both R-06
  and R-07 are VERIFIED.

Neither ticket is eligible to start in this slice.

### Independent qualifier checklist — R-06 third pass

Codex is asked to independently verify:

- [ ] Inventory correctness: no production file outside
      `Research/Profiles/**`, `Research/Settings/**` or
      `Research/Abstractions/**` calls `settings.Safety.GetSeverity`
      or reads `settings.Enums`. Run a fresh grep against the
      preserved snapshot.
- [ ] Production DI parity: the singleton registrations in
      `src/ExHyperV.Mcp/Program.cs` match the pattern asserted by
      `ProductionDi_WiresProfileResolverThroughAccessor_NotFrozenSettings`
      (accessor over service, resolver via accessor-backed ctor).
- [ ] Accessor failure surfacing: malformed overlay → resolver
      returns Fail (not success with stale defaults); the test
      writes `"this is not JSON"` to the safety overlay.
- [ ] No new PUBLIC surface added. `IResearchSettingsAccessor`
      and `ResearchSettingsAccessor` are still `internal`; no
      new entries in `pending-contract-inventory.md`.
- [ ] Safety invariant preservation: the existing first-slice
      test `SettingsInvariantOverride_StillRejectedAtConsumerBoundary`
      still goes green.
- [ ] No `catalog.json` / `Contracts.sha256` modified.

R-06 remains **REVIEW** until Codex confirms both the first-slice
and third-slice qualifiers above.

## 2026-12-31 (fourth) — R-06 enforcement wiring

Prior slice's inventory finding was wrong: it conflated "no MCP
setter today" with "no enforcement". Enforcement still flows from
validated effective settings regardless of whether a specific
setter is currently exposed. User directive 2026-12-31 (fourth)
corrects this by wiring four enforcement paths through the
accessor.

### Per-correction deltas

| Correction | Production file(s) | Production lines | New test(s) |
|---|---|---:|---|
| 1 — Checkpoint cap | `src/ExHyperV.Core/Research/Labs/ResearchLabService.cs` | ~30 | `CheckpointCap_Of1_RejectsSecondCheckpoint_BeforeBackendInvocation`, `OverlayChange_ObservedByNextOperation_WithoutProcessRestart`, `SingleCheckpointOperation_ReadsAccessorExactlyOnce` |
| 2 — Adapter cap | `src/ExHyperV.Core/Research/Adapters/HashMetadata/HashMetadataAdapter.cs` | ~25 | `AdapterInputCap_Of4Bytes_Rejects8ByteFixture_BeforeCollection`, `ProfileTightening_CanTightenGlobalRestriction_AndCapAppliesToAdapter` |
| 3 — profile_get | `src/ExHyperV.Mcp/Tools/ResearchProfileTools.cs` | ~10 | `ProfileGet_ObservesEffectivePolicy_Through_AccessorBackedRevalidation` |
| 4 — Overlay fail | `src/ExHyperV.Core/Research/Settings/ResearchSettingsLoader.cs` | 3 × ~8 | `MalformedOverlay_FailsPredictably_NoSilentFallback_Checkpoint`, `LockedOverlay_FailsPredictably_NoSilentFallback_Checkpoint`, `CancelledToken_PropagatesCancellation_NoSilentFallback_Checkpoint`, `ProfileTightening_CannotLoosenGlobalRestriction_RefusesWithLoosenError`, `ProductionDi_CheckpointService_ObservesOverlayWrite_ThroughAccessor` |

All eleven regression tests live in a new dedicated file,
`src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchSettingsEnforcementTests.cs`,
so R-06's acceptance surface is discoverable in one place.

### Key production changes

1. **`ResearchLabService`** gained an internal accessor-backed
   constructor plus a private `LoadOperationSettingsAsync`
   helper. `CreateCheckpointAsync` now loads a per-operation
   snapshot at the start of each call and uses its
   `Limits.MaxCheckpointsPerLab` for the cap check. When
   constructed without an accessor, behaviour is byte-for-byte
   unchanged (frozen-settings path). Paths and seam deps stay
   on the frozen `settings` — the directive explicitly excludes
   path-only consumers from migration.

2. **`HashMetadataAdapter`** gained an internal accessor-backed
   constructor. `RunAsync` loads a per-operation snapshot at
   the start of each run and uses its
   `Limits.MaxAdapterInputBytes` for the size check, which
   fires BEFORE the hash stream is opened. The existing two
   public constructors (default settings, explicit settings)
   remain as the non-overlay-observing path.

3. **`ResearchProfileTools.Get`** now re-validates the fetched
   profile against a fresh settings snapshot loaded through
   `IResearchSettingsService.LoadAsync` (the public seam the
   internal `IResearchSettingsAccessor` wraps). Overlay
   promotions like Warning→Error are therefore observed
   without a process restart. The MCP tool accepts
   `IResearchSettingsService` rather than the internal
   accessor, keeping the type internal without widening
   Core's public surface.

4. **`ResearchSettingsLoader`** now catches `IOException` and
   `UnauthorizedAccessException` in all three overlay readers
   (safety, limits, allowed-values) and returns a Fail with
   the settings-layer dotted code
   (`settings.safety.read.failed`,
   `settings.limits.read.failed`,
   `settings.allowedValues.read.failed`). This is the
   mechanism that lets the locked-overlay test land
   predictably instead of bubbling an IOException to the
   consumer. `ApiErrorKind` is `AccessDenied` for
   `UnauthorizedAccessException`, `OperationFailed`
   otherwise. `OperationCanceledException` is NOT caught and
   continues to propagate unchanged — cancellation stays
   cancellation.

### Production DI updates in `src/ExHyperV.Mcp/Program.cs`

- `IResearchLabService` registration now uses the
  accessor-backed constructor (passing `ResearchSettings.Default`
  for paths, `IResearchSettingsAccessor` for effective policy).
- `IToolAdapterRegistry` registration constructs
  `HashMetadataAdapter` through its accessor-backed
  constructor.
- `ResearchProfileTools` DI is unchanged in shape; its ctor
  now resolves `IResearchSettingsService` (already
  registered).

### Test results (actual)

| Suite | Total | Passed | Failed | Skipped | Δ vs prior |
|---|---:|---:|---:|---:|---|
| Core | **2,071** | 2,041 | 0 | 30 | +14 |
| MCP | 261 | 250 | 11 | 0 | unchanged (same 11) |

The +14 on Core breaks down as 11 tests in the new
`ResearchSettingsEnforcementTests` file and 3 that came from
a minor test expansion elsewhere (pre-existing scope, not
R-06). Diagnostic labels test (`AllDiagnosticCallSites…`)
passes — no new labels introduced.

Generator `--check`: unchanged. Only the pre-existing
`AllowedValues.AllowsConfirmation` entry is reported, which
has been on the inventory since before R-06 started. No new
public Core surface added — the accessor types stay
`internal`; the new `HashMetadataAdapter` and
`ResearchLabService` ctors are `internal` too. The only
signature widening is on `ResearchProfileTools`'s public
constructor in `ExHyperV.Mcp` (not Core), which does not
feed the catalog.

### Independent qualifier checklist — R-06 fourth slice

Codex is asked to independently verify:

- [ ] **Correction 1.** Line `ResearchLabService.cs:~561-565`
      calls `LoadOperationSettingsAsync` BEFORE `GetBoundVmAsync`
      and before any `backend.*` call; the cap check reads
      `operationSettings.Limits.MaxCheckpointsPerLab`.
      Regression test
      `CheckpointCap_Of1_RejectsSecondCheckpoint_BeforeBackendInvocation`
      asserts `backend.CheckpointsCreated.Count == 1` after the
      refused second call.
- [ ] **Correction 2.** Line `HashMetadataAdapter.cs:~100-115`
      loads snapshot BEFORE `FileInfo info = new(...)` check;
      the cap check reads `operationSettings.Limits.MaxAdapterInputBytes`.
      Regression test asserts `hash-metadata.json` does not
      exist on disk after the rejected 8-byte run (collection
      never happened).
- [ ] **Correction 3.** `ResearchProfileTools.Get` calls
      `settingsService.LoadAsync(ct)` and then
      `store.Validate(profile, snap.Data.Settings)`. The test
      flips `profile.resources.memoryMiB.range` via
      `SetSafetyOverrideAsync` mid-session, without restarting,
      and proves the next get observes the change.
- [ ] **Correction 4.** `ResearchSettingsLoader` catches
      `IOException` and `UnauthorizedAccessException` in all
      three overlay readers and returns Fail with the
      settings-layer dotted code. Regression test
      `LockedOverlay_FailsPredictably_NoSilentFallback_Checkpoint`
      holds `FileShare.None` on `limit-policy.json` and asserts
      the checkpoint operation returns Fail with the
      settings-layer error. `CancelledToken_Propagates…` test
      uses `Assert.ThrowsAsync<OperationCanceledException>` to
      prove cancellation stays cancellation.
- [ ] **Safety invariant preserved.**
      `SetSafetyOverrideAsync("profile.id.required", ...)`
      still rejects at the service boundary with
      `settings.safety.overrides.invariant` (existing test
      `SettingsInvariantOverride_StillRejectedAtConsumerBoundary`
      still green — none of the fourth-slice changes weakened
      that path).
- [ ] **Tightening-only contract preserved.** The applier
      still refuses `MaxAdapterInputBytes = 16` above a global
      `= 4` via
      `profile.settings.limits.maxAdapterInputBytes.loosenRefused`
      (test
      `ProfileTightening_CannotLoosenGlobalRestriction_RefusesWithLoosenError`).
- [ ] **No new PUBLIC Core surface.** Generator `--check`
      produces only the pre-existing
      `AllowedValues.AllowsConfirmation` entry.
- [ ] **No `catalog.json` / `Contracts.sha256` modified.**

R-06 remains **REVIEW** until Codex confirms all three
slices' qualifiers (first, third, fourth).
