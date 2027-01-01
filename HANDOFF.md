# HANDOFF — Research Workbench

## Current remediation state

The current worktree is `C:/sandbox-tools/ExHyperV` on
`feat/research-workbench`. R-01 is **VERIFIED**. Its source, tests and
diagnostic labels are in local commit `bd6e827a`, directly above
checkpoint `50aa3b7e`. The parallel `ExHyperV-Oracle` worktree
at `review/oracle` shares the checkpoint and has a different R-01 snapshot.

Design and review references:

- Recorded the accepted canonical identity and ownership design and
  defined its five domain terms.
  [ADR 0002](docs/adr/0002-canonical-research-identity-and-ownership.md) · [Glossary](GLOSSARY.md)
- Expanded R-02 entry containment and R-04 host preflight with acceptance
  criteria, test seams, controls and expected regressions.
  [R-02](.scratch/research-workbench/remediation/R-02-manifest-entry-containment.md) · [R-04](.scratch/research-workbench/remediation/R-04-preflight-gate-on-create.md)
- Integrated Oracle's Windows filename and volume-root fixes. The fresh
  reviewer verified the exact feature diff covering canonical lookup and
  enumeration, Completion binding, physical lab ownership, and the
  18 registered ID-taking Research tools.
  [R-01 review](.scratch/research-workbench/remediation/review-r01.md)

### Reconciled test evidence

| Worktree and run | Suite | Total | Passed | Failed | Skipped |
|---|---|---:|---:|---:|---:|
| Historical pre-T10d baseline | MCP | 252 | 241 | 11 | 0 |
| Archived `50aa3b7e` checkpoint | MCP | 255 | 244 | 11 | 0 |
| Feature R-01 convergence, reported | MCP | 258 | 247 | 11 | 0 |
| Feature R-01 convergence, reported | Core | 1,923 | 1,893 | 0 | 30 |
| Parallel Oracle R-01 run | MCP | 258 | 247 | 11 | 0 |
| Parallel Oracle R-01 run | Core | 1,928 | 1,898 | 0 | 30 |
| Verified feature R-01 targeted | Core | 195 | 188 | 0 | 7 |
| Verified feature R-01 targeted | MCP | 18 | 18 | 0 | 0 |
| Verified feature R-01 full | Core | 1,936 | 1,906 | 0 | 30 |
| Verified feature R-01 full | MCP | 258 | 247 | 11 | 0 |

The pre-T10d to feature R-01 MCP delta is **+6 total and +6 passed**.
T10d contributes three evidence cases. R-01 contributes one registered
stdio case that checks 18 tools and two lab ownership data rows. The
archived checkpoint independently reproduced the intermediate 255 total
and 244 passed. The checkpoint and feature reports contain the same 11
failing test names and identical failure diagnostics. Seven opt-in
Hyper-V cases are among the Core skips.
[Remediation worklist and case attribution](.scratch/research-workbench/remediation/README.md)

### Verification and open work

R-01 is committed locally as `bd6e827a`, directly above `50aa3b7e`.
The follow-up changes are uncommitted. Each listed ticket passed
independent review and its focused regression checks.

| Ticket | Final focused or full verification |
|---|---|
| R-02 | Core evidence 53 passed. MCP evidence 4 passed. |
| R-03 | Full Core 1,941 passed, 30 skipped, 0 failed. |
| R-04 | Core focused 73 passed. MCP Research 21 passed. |
| R-07 | Core persistence and diagnostics 67 passed. |
| R-08 | Core run transactions and diagnostics 32 passed. |
| R-11 | Core publication and transactions 43 passed after review. |
| R-12 | Core cancellation, Completion and diagnostics 63 passed. |
| R-14 | Core evidence, Completion and diagnostics 76 passed. |

### Cumulative qualification (2026-12-30)

Commands run against the current tree:

```text
dotnet test src/ExHyperV.Core.Tests/ExHyperV.Core.Tests.csproj -c Debug --no-restore --nologo
dotnet test src/ExHyperV.Mcp.Tests/ExHyperV.Mcp.Tests.csproj -c Debug --no-restore --nologo
```

| Suite | Total | Passed | Failed | Skipped | Exit |
|---|---:|---:|---:|---:|---:|
| Core | 2,013 | 1,983 | 0 | 30 | 0 |
| MCP | 261 | 250 | 11 | 0 | 1 (runner reports test failure) |

Core skips were host-gated Windows integration (including live Hyper-V),
disabled desktop graphics integration, and the elevated-token case that
requires an unsplit elevated user token. Reparse-point fixtures did run:
the suite successfully created junctions and hardlinks. Skips are not
counted as passes. Live Hyper-V steps are listed below.

All 11 current MCP failing test names match both archived checkpoint
logs (`$env:TEMP/oracle-mcp-full.log` and
`$env:TEMP/ExHyperV-R04-Mcp.log`):

1. `AllToolsPromptsAndResourcesLocalizeCleanlyInEnAndZhCn`
2. `ZhCnLocalizesEveryToolTitleDescriptionParameterPromptAndResource`
3. `VmAllowlistEnforcesScopeBlocksReflectionBypassAndPreventsReDoS`
4. `ProfileAccessAndLoadingAreIndependent`
5. `StdioListsContractsReturnsStructuredDataAndFiltersTools`
6. `CliUtilityCommandsVerifyContractsVersionAndApiCatalogExitZero`
7. `CoreIndexLoadsOnceOnDemandWithoutOpeningTheGuide`
8. `CorePublicContractHasBeenReviewed`
9. `GenericApiCannotBypassDomainOrReadonlyPolicy`
10. `ConsoleSnapshotsTravelByValueAndRemoteCallsCannotTransferFrameOwnership`
11. `ApiToolsNonAdminBlocksPrivilegedConstructorAndAllowsUnprivilegedReadOnlyQuery`

This is a name-level comparison only. There are no newly failing test
names. MCP is not fully green, and each historical failure still needs
root-cause attribution before R-15 can be VERIFIED. Relative to the
previous full Core run (1,956 passed, 30 skipped), this run has 27 more
passing cases and no failures. MCP remains at 250 passed, 11 failed,
0 skipped.

### Capability and ticket reconciliation

| Ticket | Actual tree/status |
|---|---|
| R-01 | VERIFIED, committed as `bd6e827a` above `50aa3b7e`. |
| R-02, R-04, R-11, R-12, R-14 | VERIFIED; implemented in uncommitted tree with focused checks and independent review recorded. |
| R-03 | REVIEW: green implementation, but `AttributesToSkip` criterion conflicts with one-level enumeration that reports link nodes before refusing descent. |
| R-07 | REVIEW: green implementation, but error-kind criterion asks for `Internal`/`TransientFailure`; the existing enum supports neither and implementation uses `OperationFailed`. |
| R-08 | REVIEW: green implementation, but timeout criterion asks for `TransientFailure`; the existing enum supports neither and implementation uses `OperationFailed`. |
| R-05, R-09, R-10, R-13 | Not implemented; remain dependency-blocked. |
| R-06 | Not implemented and paused by explicit user instruction. It is not eligible despite having no technical dependencies. |
| R-15 | Not verified. Full suites ran, but MCP failure attribution and live Windows opt-in evidence are still missing. |

In `.scratch/gui-improvements/`, UX-01, E-01, E-07, N-01, EV-01
and EV-02 are **PLANNED**. Other listed candidates remain backlog or
deferred according to their docs. Source confirms no Research references
in `ExHyperV.App`; the current surface is MCP plus Core services. The
only registered production research adapters are `HashMetadataAdapter`
and `NoopAdapter`. `procdump-manual` is a profile catalogue descriptor,
not an executable adapter. `HashMetadataAdapter` hashes and reads PE
metadata from a host file; it does not execute the binary. General guest
execution tools and VM checkpoint operations exist separately, but E-01's
timeboxed run, captured stdout/stderr, automatic revert, and linked
evidence flow are not implemented.

### Current product walkthrough and live qualification

There is no Research Workbench page in the current WinUI app, so the
available operator surface for the research lifecycle is the registered
MCP toolset. The source-level sequence is:

1. Call `research_profile_list`, then `research_profile_get` and
   `research_profile_resolve` for the selected profile. The shipped
   `windows-binary-triage` profile deliberately contains a
   `REPLACE_ME` base-image hash and does not resolve until a local
   overlay supplies a real baseline identity/hash.
2. With an authorized lab and a resolving profile, call
   `research_run_plan(profileId, labId)`. Read the returned findings;
   acknowledge each required confirmation with
   `research_run_ack_confirmation` and each warning with
   `research_run_ack_warning` plus a reason.
3. Call `research_run_start`, then
   `research_run_execute(runId, targetPath)` with the authorized benign
   binary's absolute host path. In the verified adapter set, the useful
   operation is `hash-metadata`: it records file hashes and PE metadata.
   It does not launch the binary or run it inside the guest.
4. Call `research_run_get` to inspect outcomes, then
   `research_evidence_finalize(runId)` and
   `research_evidence_verify(runId)`. The verifier reports checksum
   integrity only; `ProvenanceVerified` is null by ADR 0001.

This turn did not call those tools or execute a test binary. The current
chat has no attached MCP session, configured research profile/lab root,
or user-provided binary path, and live Hyper-V qualification is still
outstanding. Unit-test passes are not a demonstrated product run. To
complete the product evaluation, attach the running MCP server and
provide the authorized benign binary path plus a lab/profile that is
safe to use. Then exercise the sequence above and record actual tool
responses and bundle verification before considering E-01.

For live Hyper-V qualification, on an elevated Windows host with
Hyper-V available and an authorized disposable baseline VHDX: verify
host capability first, run
`src/ExHyperV.Core.Tests/Scripts/Test-Core.ps1 -Suite Windows`, retain
the test output, then use a disposable offline/private lab to qualify
plan → preflight → create → start → checkpoint/restore → stop → destroy.
Record host OS/build, Hyper-V and elevation state, baseline VHDX SHA-256,
each command/tool response, and resulting VM/disk ownership checks.
Do not use a production VM or claim qualification from unit tests.

### Code review reconciliation

The independent Standards review found no production-code breach of
AGENTS.md or concrete Fowler smell. It found the remediation-folder
layout differed from the local issue-tracker convention; the worklist
now records that these are qualification specs whose master table is
the status source of truth.

The independent Spec review found three ticket/implementation mismatches.
R-03's documented `AttributesToSkip` requirement conflicts with the
one-level no-follow traversal that inspects link nodes before descent.
R-07 and R-08 ask for `ApiErrorKind.Internal`/`TransientFailure`, values
that are not in the current enum; their implementations report
`OperationFailed`. Those tickets are now REVIEW, not VERIFIED. Their
implementations and tests remain intact. Reconcile the expected contracts
and independently re-review before restoring VERIFIED.

R-06 remains paused by explicit user instruction. R-05, R-09, R-10, R-13
and R-15 are dependency-blocked, and Issue 10 remains open.
[Remediation worklist](.scratch/research-workbench/remediation/README.md)

## Historical T10d handoff

The sections below preserve the original session record. Use the current
state above for branch, test counts and next action.

Date recorded: 2026-12-29. Session paused at a safe boundary because the
user's weekly usage limit is nearly exhausted. **Nothing is committed.**

## 1. Branch, working tree, commit status

- Branch: `main` (also treated as PR target for this fork).
- Remote: `origin` → `kdairatchi/ExHyperV` (the user's fork);
  upstream expected at `Justsenger/ExHyperV` (not inspected this session).
- Last commit on branch: `7bdf123c Update README.md`. No new commits were
  created in this session.
- Uncommitted modifications (10 files, all pre-existing + T10d labels/registry):
  - `AGENTS.md`
  - `src/ExHyperV.Core.Tests/ExHyperV.Core.Tests.csproj`
  - `src/ExHyperV.Core.Tests/Regression/Core/ArchitectureTests.cs`
  - `src/ExHyperV.Core.Tests/Scripts/Test-Core.ps1`
  - `src/ExHyperV.Core.Tests/Tools/Catalog/Program.cs`
  - `src/ExHyperV.Core/ExHyperV.Core.csproj`
  - `src/ExHyperV.Core/Infrastructure/Diagnostics/LogRecord.Labels.cs`
    *(added `Execute`, `ExecuteCoreAsync`, `ResearchEvidenceTools`, `ResearchRunTools`, `ResearchLabTools`, `ResearchProfileTools` across the session)*
  - `src/ExHyperV.Mcp/Hosting/McpLaunchOptions.cs`
  - `src/ExHyperV.Mcp/Hosting/ToolRegistry.cs`
    *(now wires `ResearchSettingsTools`, `ResearchProfileTools`, `ResearchLabTools`, `ResearchRunTools`, `ResearchEvidenceTools`)*
  - `src/ExHyperV.Mcp/Program.cs`
    *(DI for IResearchProfileStore, ProfileResolver, ILabHyperVBackend, IResearchLabService, ResearchSettings, IResearchRunService, IToolAdapterRegistry, IResearchAdapterRunner, IResearchCompletionStore, IResearchEvidenceBundleWriter, IResearchEvidenceVerifier, IResearchEvidenceService and all five tool classes)*
- Untracked (new paths created this session unless noted otherwise):
  - `.scratch/` — spec, decisions, map, issues/01..14 (pre-existing content; issue status lines 05/08/09/10 updated this session)
  - `GLOSSARY.md` — **new** (T10d domain-modeling output: Completion, Evidence integrity, Authenticated provenance, Execution claim)
  - `docs/` — contains `agents/issue-tracker.md`, `agents/domain.md` (pre-existing) and **new** `adr/0001-evidence-integrity-only-no-provenance.md`
  - `research/` — pre-existing
  - `src/ExHyperV.Core.Tests/Integration/ResearchLabBackendIntegrationTests.cs` — pre-existing
  - `src/ExHyperV.Core.Tests/Regression/Core/Research/` — now contains ProfileResolverTests additions, `ResearchAdapterRunnerTests`, `ResearchRunEndToEndTests`, **new** `ResearchEvidenceServiceTests.cs`, **new** `ResearchEvidenceVerifierT10dTests.cs`, **new** `ResearchEvidenceReparsePointTests.cs`
  - `src/ExHyperV.Core/Research/` — the full Core research module, plus these **new in T10d**: `Runs/IResearchEvidenceService.cs`, `Runs/ResearchEvidenceService.cs`, `Runs/IResearchCompletionStore.cs`, `Runs/ResearchCompletionStore.cs`, `Runs/CompletionJsonContext.cs`, `Runs/FinalizationReceipt.cs`
  - `src/ExHyperV.Mcp.Tests/Research/` — `ResearchLabToolsTests.cs`, `ResearchRunToolsTests.cs`, **new** `ResearchEvidenceToolsTests.cs`
  - `src/ExHyperV.Mcp/Tools/ResearchEvidenceTools.cs` — **new** T10d
  - `src/ExHyperV.Mcp/Tools/ResearchLabTools.cs`, `ResearchProfileTools.cs`, `ResearchRunTools.cs`, `ResearchSettingsTools.cs` — pre-existing T10a–c

Do not commit automatically. Follow the project's commit convention (Chinese
scope-prefix seen in recent log) when the user requests commit/PR work.

## 2. Tickets — completed vs pending (with evidence)

Status strings are deliberately "implemented and qualified, uncommitted"
per the user's correction in this session — nothing is "shipped" while the
tree is unmerged.

| Ticket | Status now | Evidence |
|---|---|---|
| 05 — Run lifecycle, run.json manifest, UTC + run IDs | implemented and qualified, uncommitted | `ResearchRunService` (plan/start/record/complete/cancel/error) + T10a–c MCP surface; 20/20 runner tests pass; T10c integration tests pass |
| 08 — HashMetadataAdapter | implemented and qualified, uncommitted | used by T10c end-to-end + T10d evidence end-to-end against real file bytes |
| 09 — Evidence bundle writer and verifier | **in-progress** (T10d) | writer + verifier qualified at their seam; T10d added by-runId integration, reparse-point hardening, distinct Missing/Modified/Extra/Incomplete, checksum-vs-provenance; still uncommitted |
| 10 — MCP research tools | **open** (closes at T10d qualification) | `research_settings_*`, `research_profile_*` (3), `research_lab_*` (11), `research_run_*` (8), `research_evidence_*` (2) all implemented; T10d qualification is the final gate |
| 11, 12, 13, 14 and others | untouched | not re-verified this session; status strings left as the earlier agent left them, per the user's instruction |

## 3. T10d red-green-refactor progress

Twelve vertical slices were planned. Slices 1–11 complete and green at
the per-slice filter; the full-suite rerun is intentionally not done
(user's "no full test-suite runs" instruction at handoff time).

| Slice | Behavior | Status | Red test proof |
|---|---|---|---|
| 1 | FinalizeAsync refuses while run state is Running | green | `Finalize_WhileRunStillRunning_IsRefused_BeforeWriterIsInvoked` red at first (missing types) → passed |
| 2 | FinalizeAsync refuses when manifest already committed; bytes unchanged | green | `Finalize_WhenAlreadyCommitted_RefusesWithoutOverwriting_ProtectsCommittedManifest` |
| 3 | FinalizeAsync refuses when no persisted completion | green | `Finalize_WithNoPersistedCompletion_IsRefused` |
| 4 | FinalizeAsync happy path returns receipt with FinalState preserved | green | `Finalize_WithPersistedCompletion_CommitsManifest_AndReturnsReceipt_PreservingFinalState` |
| 5 | FinalizeAsync preserves Errored and Cancelled terminal states in receipt | green | `Finalize_PreservesTerminalFailureStatesInCommittedManifest` ×2 DataRows |
| 6 | Verifier result exposes ExtraFiles, IncompleteFiles, ChecksumVerified, ProvenanceVerified=null | green | `Verify_ReportsChecksumAndProvenanceDistinctly_ProvenanceIsNull`, `Verify_ExtraFileOnDisk_IsReportedInExtraFiles_NotInFilesList`, `Verify_WritingSidecar_IsReportedInIncompleteFiles_DistinctlyFromExtras` |
| 7 | Writer refuses reparse points under artifacts/ | green | `Writer_RefusesToCommit_WhenArtifactsSubtreeContainsAJunction` (Inconclusive if junctions disallowed on host) |
| 8 | Verifier flags reparse points as `bundle.unsafeLink` and refuses to attest | green | `Verifier_FlagsReparsePoint_AsIntegrityError_NotAsExtra` (Inconclusive if junctions disallowed) |
| 9 | Runner saves `ResearchRunCompletion` via `IResearchCompletionStore` on terminal | green | `Execute_OnSuccess_PersistsCompletionForLaterFinalize` |
| 10 | MCP `research_evidence_finalize` + `research_evidence_verify` tool shape | green | `Research_Toolset_Exposes_Both_Evidence_Tools` |
| 11 | MCP end-to-end with real adapter: finalize commits, verify clean, tamper detected, missing distinct from modified | green | `EndToEnd_RealAdapter_FinalizeCommits_VerifyClean_TamperDetectedDistinctFromMissing`, `Finalize_WithoutRun_FailsFastWithRunNotFound_DoesNotWriteBundle` |
| 12 | **Pending**: full-suite reconciliation (Core + MCP totals; confirm no new regressions) | **NOT DONE** | would need a full `dotnet test` run on both projects |

Red → green discipline evidence: each slice's red build or failing test
output is in the session's bash task logs
(`C:\Users\Dr34d\AppData\Local\Temp\claude\3e21e0821646938e\02c2d1a6-0af2-4523-a311-13b850512ffa\tasks\`).

## 4. All files added or changed in T10d

**Core — new**:
- `src/ExHyperV.Core/Research/Runs/FinalizationReceipt.cs`
- `src/ExHyperV.Core/Research/Runs/IResearchCompletionStore.cs`
- `src/ExHyperV.Core/Research/Runs/IResearchEvidenceService.cs`
- `src/ExHyperV.Core/Research/Runs/ResearchCompletionStore.cs`
- `src/ExHyperV.Core/Research/Runs/ResearchEvidenceService.cs`
- `src/ExHyperV.Core/Research/Runs/CompletionJsonContext.cs`

**Core — changed**:
- `src/ExHyperV.Core/Research/Runs/BundleVerificationResult.cs` — added `ExtraFiles`, `IncompleteFiles`, `ChecksumVerified` (alias), `ProvenanceVerified` (nullable).
- `src/ExHyperV.Core/Research/Runs/ResearchEvidenceVerifier.cs` — populates the new fields; flags reparse points with `bundle.unsafeLink`; keeps extras under flagged reparse points out of the Extras list.
- `src/ExHyperV.Core/Research/Runs/ResearchEvidenceBundleWriter.cs` — refuses to finalize when the `artifacts/` subtree contains any reparse point.
- `src/ExHyperV.Core/Research/Runs/ResearchAdapterRunner.cs` — optional `IResearchCompletionStore` ctor param; persists `ResearchRunCompletion` on terminal before returning.
- `src/ExHyperV.Core/Infrastructure/Diagnostics/LogRecord.Labels.cs` — labels (`ResearchEvidenceTools`, etc.).

**Tests — new**:
- `src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchEvidenceServiceTests.cs`
- `src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchEvidenceVerifierT10dTests.cs`
- `src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchEvidenceReparsePointTests.cs`
- `src/ExHyperV.Mcp.Tests/Research/ResearchEvidenceToolsTests.cs`

**Tests — changed**:
- `src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchRunEndToEndTests.cs` — added `Execute_OnSuccess_PersistsCompletionForLaterFinalize`.

**MCP — new**:
- `src/ExHyperV.Mcp/Tools/ResearchEvidenceTools.cs`

**MCP — changed**:
- `src/ExHyperV.Mcp/Hosting/ToolRegistry.cs` — `PublicMethods<ResearchEvidenceTools>()`.
- `src/ExHyperV.Mcp/Program.cs` — DI wiring for `IResearchCompletionStore`, `IResearchEvidenceBundleWriter`, `IResearchEvidenceVerifier`, `IResearchEvidenceService`, `ResearchEvidenceTools`; runner now gets the completion store.

**Domain — new**:
- `GLOSSARY.md` (root): Completion, Evidence integrity, Authenticated provenance, Execution claim.
- `docs/adr/0001-evidence-integrity-only-no-provenance.md`.

**Ticket status lines updated**:
- `.scratch/research-workbench/issues/05-run-lifecycle-and-manifest.md`
- `.scratch/research-workbench/issues/08-hash-metadata-adapter.md`
- `.scratch/research-workbench/issues/09-evidence-bundle-writer-and-verifier.md`
- `.scratch/research-workbench/issues/10-mcp-research-tools.md`

## 5. Outstanding T10d implementation tasks

In priority order for the next session:

1. **Full-suite qualification rerun** (slice 12). Execute the resume
   commands in section 10 and confirm the delta against the pre-T10d
   baseline (Core 1892/1862/0/30; MCP 252/241/11/0). Expected delta:
   Core +~10 tests, 0 new failures. The MCP expectation of +3 covered
   T10d only. The current MCP comparison includes another +3 for R-01.
2. **Two-axis code review** via `mattpocock-skills:code-review` — a
   standards pass (does the code follow the repo's documented conventions?)
   and a spec pass (does T10d satisfy the user's stated requirements?).
   Required before Issue 10 closes.
3. **Issue 10 closure** — after 1 and 2 pass, move its status to
   "implemented and qualified, uncommitted".
4. **Retro + architecture pass** via `mattpocock-skills:codebase-design`
   DEEPENING.md if any seams look thin after the review.

## 6. Core and MCP test results (most recent per project)

- **Core** (full run earlier in the session, after T10c green and before
  T10d red): 1892 total / 0 failed / 1862 succeeded / 30 skipped;
  dotnet exit 0.
  - Per-filter runs during T10d: all green (ResearchEvidenceServiceTests
    6/6; ResearchEvidenceVerifierT10dTests 3/3; ResearchEvidenceReparsePointTests
    2/2 on this host; ResearchRunEndToEndTests 5/5; combined
    ResearchEvidence + runner + end-to-end 55/55).
  - 30 skips remain pre-existing. 29 of those are
    `DesktopConsoleGraphicsTests` class-init `Assert.Inconclusive`
    (Windows graphics integration disabled on this host); 1 is the
    long-standing suite-runner skip-handling ticket. **No test method
    actively failed in the last full Core run.**

- **MCP** (full run earlier in the session, after T10c green and before
  T10d red): 252 total / 11 failed / 241 succeeded / 0 skipped;
  dotnet exit 2.
  - All 11 MCP failures are **pre-existing** — identified during T10b
    isolation before this session's T10 work began. They predate T10 and
    must be treated as outstanding defects, not regressions.
  - Categories (as surfaced in earlier triage): localization parity
    failures (×2), MCP registry profile-count drift, API authorization /
    allowlist / contract test failures.
  - Per-filter T10d MCP runs: ResearchEvidenceToolsTests 3/3 green;
    ResearchRunToolsTests 3/3 green; ResearchLabToolsTests 9/9 green.

- **Runner exit-code quirk**: `Test-Core.ps1 -Suite All` is known to exit
  1 whenever any test is `Skipped`, treating skip as unexecuted. Tracked
  as a separate runner issue; it does not indicate a failing test.

## 7. Security decisions, ADRs, outstanding risks

**ADR filed this session**:
- `docs/adr/0001-evidence-integrity-only-no-provenance.md` — v0.1 ships
  integrity (SHA-256) only. Authenticated provenance is deferred and
  reported as `ProvenanceVerified: null`. The verifier's name "verify"
  intentionally means checksum only; later work can add signatures
  without redefining this contract.

**Security properties added in T10d**:
- **Execute cannot bypass StartAsync's confirmation gate** — proven by
  T10c MCP test and preserved in T10d (no new path to Execute).
- **Finalize cannot be called while a run is Running** — covered by
  slice 1 test.
- **Finalize cannot silently re-finalize** — covered by slice 2 test
  (manifest bytes byte-identical after refusal).
- **Finalize cannot be fed a caller-supplied completion or bundle path**
  — the only parameter is `runId`; everything else is resolved
  server-side.
- **Writer refuses reparse points under artifacts/** — prevents a
  junction in the bundle from hashing content outside it.
- **Verifier reports reparse points as `bundle.unsafeLink` errors**,
  distinct from benign extras.

**Outstanding risks / known-not-done**:
- 11 pre-existing MCP failures (localization, registry count, API
  authorization/allowlist/contract). Tracked in Issue 10 context. The
  user flagged a dedicated qualification sprint for these before
  release. `mattpocock-skills:diagnosing-bugs` is the assigned skill.
- An adversary with write access to a committed bundle can rewrite
  files **and** `manifest.sha256` simultaneously; integrity verification
  would then pass. ADR 0001 names this gap; closing it requires
  authenticated provenance.
- Reparse-point tests are tolerant of hosts that cannot create
  junctions (they `Assert.Inconclusive`). Running on an elevated
  Windows host that allows `mklink /J` will exercise them.

## 8. Matt Pocock skills actually invoked this session

Explicitly loaded via the Skill tool:
- `mattpocock-skills:codebase-design` — before drafting `IResearchEvidenceService`.
  Produced: a deep-module interface with internal seams
  (`IResearchCompletionStore`, `IResearchEvidenceBundleWriter`,
  `IResearchEvidenceVerifier` kept internal; only the service surfaces).
  Rejected alternatives recorded in-session: extending
  `IResearchRunService` (would bloat a crowded interface) and static
  free functions (not swappable).
- `mattpocock-skills:tdd` — drove the red-green loop for slices 1–11.
  Seams agreed up front (section 3); one test per slice; red before
  green.
- `mattpocock-skills:domain-modeling` — before crystallising the four
  T10d terms. Produced: `GLOSSARY.md` and ADR 0001.

**Skills assigned but not yet invoked** (kept for the next session):
- `mattpocock-skills:code-review` — the two-axis review before Issue 10
  closes.
- `mattpocock-skills:diagnosing-bugs` — for the 11 pre-existing MCP
  failures during the qualification sprint.
- `mattpocock-skills:research` — future binary-analysis tool integration
  (T12 or later).
- `mattpocock-skills:pr` — fork release prep.
- `mattpocock-skills:wizard` — lab provisioning onboarding (post-release).

**Explicitly reported absent in this session's listing**:
- `setup-matt-pocock-skills`, `grill-with-docs`,
  `improve-codebase-architecture`, `to-spec`, `to-tickets`, `implement`,
  `retro`. The per-repo setup those commands create was already in
  place, so their absence did not block the session. If the next
  session needs `/implement` specifically, install the plugin that
  provides it.

## 9. Resume commands (exact)

Everything is uncommitted; nothing to pull. From `C:\sandbox-tools\ExHyperV`:

**Full-suite reconciliation (slice 12)**:
```sh
set -o pipefail
dotnet test src/ExHyperV.Core.Tests/ExHyperV.Core.Tests.csproj -c Debug --nologo 2>&1 | tee /tmp/core-full.log
echo "---CORE-EXIT:$?---"
dotnet test src/ExHyperV.Mcp.Tests/ExHyperV.Mcp.Tests.csproj -c Debug --nologo 2>&1 | tee /tmp/mcp-full.log
echo "---MCP-EXIT:$?---"
```

Original T10d-only expectations against the pre-T10d baselines:
- Core: +~10 tests, same 0 failed, same 30 skipped (±2 if the host
  cannot create junctions for the reparse-point tests — they go
  Inconclusive).
- MCP: +3 tests from the evidence slice. The current feature result
  includes three additional R-01 cases for an observed total delta of +6.

**Two-axis review** (after suites are clean):
```
Skill(mattpocock-skills:code-review)
```
Target: the uncommitted diff against `main`. Report both axes
(standards + spec) side by side.

**Resume context** for the next coding session:
Read in order: this file, `.scratch/research-workbench/spec.md`,
`.scratch/research-workbench/issues/09-*.md`,
`.scratch/research-workbench/issues/10-*.md`, `GLOSSARY.md`, and
`docs/adr/0001-evidence-integrity-only-no-provenance.md`.

## 10. Remaining milestones

1. **T10d qualification sprint** (immediate next action, section 9).
2. **Issue 10 closure** — depends on 1 passing.
3. **T12 — Manual handoff descriptors for WinDbg/cdb and ProcDump**
   (`.scratch/research-workbench/issues/12-manual-handoff-descriptors.md`).
   Scope per that ticket.
4. **Dedicated pre-release qualification sprint** for the 11
   outstanding MCP failures (localization ×2, registry profile count,
   API authorization/allowlist/contract). The user's standing position
   is that these must be understood and resolved before ship, not
   waived.
5. **Retro + `improve-codebase-architecture`** after 4 (or its
   equivalent under the installed skill set).
6. **Release prep** via `mattpocock-skills:pr`, including a final
   commit grouping decision for the uncommitted tree.

## 11. Historical next action

The original handoff called for a T10d-inclusive suite run and two-axis
review. The current worktree's next action is in the opening section
of this handoff.

## 12. Demonstrated MCP capabilities (2026-12-30 walkthrough)

A restricted MCP stdio session was run against
`src\ExHyperV.Mcp\bin\Debug\net11.0-windows\ExHyperV.Mcp.exe` with
`--access read --toolsets research --loading all`. Each call was
preceded by a pre-flight audit of the Core method body: the claim
"non-mutating" rested on reading the Core source, not on
`[McpServerTool(ReadOnly = true)]` attribute or on tool-list
filtering alone. Post-hoc check confirmed
`C:\Users\Dr34d\AppData\Local\ExHyperV\Research` was never created.

### 12.1 Successful tool calls (data returned)

| Tool | Result | Notable |
|---|---|---|
| `server_info` | OK | `readOnly:true`, `access:"read"`, `profile:"full"`, `capabilityCount:13`, `isAdministrator:false`, `coreVersion:2.0.0.0`. |
| `server_requests` | OK | `total:0` — no durable request receipts under this profile. |
| `research_profile_list` | OK | Data `["windows-binary-triage","windows-binary-triage-networked"]`. |
| `research_lab_list` | OK | Empty — workspaces root does not exist. |
| `research_run_list` | OK | Empty — evidence root does not exist. |
| `research_settings_get` | OK | Effective settings loaded. Overlays `safety-policy.json`, `limit-policy.json`, `allowed-values.json` all state `Absent`. `issues:[]`. Global limits: vcpu 1-64, memoryMiB 512-262144, diskGiB 10-4096, retention 1-3650 days, max 8 checkpoints/lab, max 2 GiB adapter input. Allowed `isolationMode = [offline, private, networked]`. Allowed `confirmations = [start, destroy, network, restore, deleteCheckpoint]`. |

### 12.2 Expected failure calls (NotFound / InvalidArgument)

| Tool | Result | Notable |
|---|---|---|
| `research_profile_get` id=`windows-binary-triage` | `InvalidArgument` | `profile.baseImage.sha256.pattern: ...got 'REPLACE_ME'. Overlay this profile with a real image hash before use.` **Get validates on load — see observation `.scratch/research-workbench/observations/profile-get-validates.md`.** |
| `research_profile_resolve` id=`windows-binary-triage` | `InvalidArgument` | Same error. Resolver surfaces the first Error-severity finding and aborts composition. |
| `research_lab_get` labId=`test-nonexistent-lab` | `NotFound` | `lab.notFound: no manifest for labId 'test-nonexistent-lab'`. |
| `research_run_get` runId=`test-nonexistent-run` | `NotFound` | `run.notFound: no manifest for runId 'test-nonexistent-run'`. |
| `research_lab_checkpoint_list` labId=`test-nonexistent-lab` | `NotFound` | Short-circuits on `GetAsync` before reaching the Hyper-V backend (`backend.ListCheckpointsAsync` was not called). |
| `research_evidence_verify` runId=`test-nonexistent-run` | `NotFound` | `evidence.bundle.notFound: no evidence directory exists for the selected run.` Note: the id canonicalizes successfully; the failure is at `InspectBundleRoot`, not at identity resolution. |

### 12.3 Tools demonstrated vs full dedicated set

Demonstrated (restricted, read-only): **10 of 10** read-only `research_*` tools + 3 server tools (`server_info`, `server_requests`, `server_task_release` — the last was not invoked but was in the tools/list output).

Not demonstrated — out of scope for the walkthrough (destructive or stateful): `research_settings_set_safety_override`, `research_settings_remove_safety_override`, `research_settings_set_allowed_values`, `research_settings_reset`, `research_lab_plan`, `research_lab_create`, `research_lab_start`, `research_lab_stop`, `research_lab_destroy`, `research_lab_checkpoint_create`, `research_lab_checkpoint_restore`, `research_lab_checkpoint_delete`, `research_run_plan`, `research_run_ack_confirmation`, `research_run_ack_warning`, `research_run_start`, `research_run_execute`, `research_run_cancel`, `research_evidence_finalize`. Total: 16 undemonstrated tools, all requiring state mutation.

### 12.4 Authorization observation (reinforces R-16)

The two successful runs demonstrate the exact concern R-16 captures: calls returned data despite the global `contractReviewed` boolean being `false`. The dedicated `research_*` handlers do not call `ApiPolicy.Demand`; authorization in this walkthrough came from a source-level pre-flight audit of the Core method bodies. An operator who skipped that audit would have been trusting the `[McpServerTool(ReadOnly=true)]` attribute and the `--access read` filter as the whole authorization story. **R-16 is the fix**; the restricted session worked because the audit substituted for the missing per-call gate. See
`.scratch/research-workbench/remediation/R-16-dedicated-mcp-per-call-authorization.md`
(BACKLOG, P1).

### 12.5 Scratchpad artifacts (retained until walkthrough ends)

- `C:\Users\Dr34d\AppData\Local\Temp\claude\s\480910810994\scratchpad\mcp-restricted-session.ps1` — session 1 (profile + settings).
- `C:\Users\Dr34d\AppData\Local\Temp\claude\s\480910810994\scratchpad\mcp-restricted-session-2.ps1` — session 2 (labs, runs, checkpoints, evidence).

### 12.6 Prerequisites before live provisioning

See `.scratch/research-workbench/live-provisioning-prerequisites.md` for
the enforced gate list before any lab is actually provisioned, binary
executed, or TestVM touched.

## 13. R-07 + R-08 reconciliation (2026-12-30, Matt Pocock TDD slice)

User decision 2026-12-30 approved Option 2 (textual sub-codes + existing
`CoreErrorCode` enum). The slice landed under the Matt Pocock `tdd` skill:
red tests first, then production green.

### 13.1 Stable diagnostic semantics

The `ApiResponse.DiagnosticCode` field (`CoreErrorCode` enum) is now the
machine-readable contract for retryability-relevant failures in the
Research manifest-write and transaction paths. Textual sub-codes in the
error message (`run.transaction.timeout`, `run.manifest.writeFailed`,
etc.) are preserved for callers that key off strings; the structured
field is the stable channel.

| Condition | `ErrorKind` | `DiagnosticCode` | Classified by |
|---|---|---|---|
| Transaction timeout — `AddConfirmationAsync`, `AcknowledgeWarningAsync`, `StartAsync`, `CancelAsync`, `AddStepRunningAsync`, `AddStepResultAsync` (via `TransformAsync`) | `OperationFailed` | `OperationTimedOut` | Explicit `.WithDiagnostic(CoreErrorCode.OperationTimedOut)` chain. |
| Transaction timeout — `FinalizeAsync` | `OperationFailed` | `OperationTimedOut` | Explicit `.WithDiagnostic(CoreErrorCode.OperationTimedOut)` chain. |
| Transaction timeout — `SaveAsync` (completion) | `OperationFailed` | `OperationTimedOut` | Explicit `.WithDiagnostic(CoreErrorCode.OperationTimedOut)` chain. |
| Manifest write — contention (HResult 0x80070020 ERROR_SHARING_VIOLATION, 0x80070021 ERROR_LOCK_VIOLATION) | `OperationFailed` | `FileInUse` | `CoreErrorClassifier.ClassifyEmbeddedHResults` on the caught `IOException`. |
| Manifest write — disk full (HResult 0x80070070, 0x80070027) | `OperationFailed` | `DiskFull` | Same classifier. |
| Manifest write — unrelated IOException (no matching HResult) | `OperationFailed` | `None` | No over-classification. |
| Manifest write — `UnauthorizedAccessException` | `AccessDenied` | `AccessDenied` | Separate `catch` block in `WriteAsync`; `Classify` keys off `ApiErrorKind`. |
| Successful write | `None` (Success=true) | `None` | — |
| Cancellation | `Cancelled` (propagated as `OperationCanceledException`) | `OperationCancelled` | `Classify` keys off `ApiErrorKind.Cancelled`. |

### 13.2 Why the existing field, not a new enum

`ApiErrorKind` is unchanged. `CoreErrorCode` already carried
`OperationTimedOut`, `FileInUse`, `DiskFull`, `AccessDenied`,
`OperationCancelled`, `None`, etc. The user's "prefer an existing
machine-readable diagnostic field" directive points at `DiagnosticCode`.
No new enum member, no catalog entry, no fingerprint shift.

### 13.3 Production changes (minimal surface)

- `src/ExHyperV.Core/Research/Runs/ResearchRunService.cs`:
  `TransformAsync` timeout now chains
  `.WithDiagnostic(CoreErrorCode.OperationTimedOut)` onto the failure.
- `src/ExHyperV.Core/Research/Runs/ResearchEvidenceService.cs`:
  same chain on the `FinalizeAsync` acquire-timeout path; added an
  `internal` constructor overload accepting
  `TimeSpan transactionTimeout` (default preserved; test-only
  injectability).
- `src/ExHyperV.Core/Research/Runs/ResearchCompletionStore.cs`:
  same chain on the `SaveAsync` acquire-timeout path; added an
  `internal` constructor overload accepting
  `TimeSpan transactionTimeout` (default preserved).

No public contract change. No catalog diff. `Contracts.sha256`
unchanged.

### 13.4 New tests

`src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchErrorDiagnosticTests.cs`
— 10 tests:

| # | Test | Asserts |
|---|---|---|
| 1 | `RunTransaction_Timeout_SurfacesOperationTimedOutDiagnosticCode` | `DiagnosticCode == OperationTimedOut` on run-transaction timeout. |
| 2 | `EvidenceFinalize_Timeout_SurfacesOperationTimedOutDiagnosticCode` | Same on `FinalizeAsync` timeout. |
| 3 | `CompletionStoreSave_Timeout_SurfacesOperationTimedOutDiagnosticCode` | Same on `SaveAsync` timeout. |
| 4 | `RunWrite_Contention_SurfacesFileInUseDiagnosticCode` | `FileInUse` on 0x80070020 IOException. |
| 5 | `RunWrite_DiskFull_SurfacesDiskFullDiagnosticCode` | `DiskFull` on 0x80070070 IOException. |
| 6 | `RunWrite_GenericIOException_LeavesDiagnosticCodeAsNone` | No over-classification. |
| 7 | `RunWrite_PermissionFailure_StaysAccessDenied` | `AccessDenied` kind + code remain for `UnauthorizedAccessException`. |
| 8 | `RunWrite_Success_HasNoDiagnosticCode` | Successful publication carries no diagnostic. |
| 9 | `RunTransaction_AfterTimeout_RetrySucceeds` | Retry after timeout succeeds cleanly. |
| 10 | `RunWrite_ContentionPreservesExistingManifestBytes` | Contention failure does not mutate on-disk manifest. |

### 13.5 TDD red/green discipline

- **Red confirmed retroactively**: `RunTransaction_Timeout_...` was run
  with the `.WithDiagnostic(CoreErrorCode.OperationTimedOut)` chain
  temporarily reverted in `ResearchRunService.cs`. The test failed
  with `Expected: OperationTimedOut, Actual: None` at
  `ResearchErrorDiagnosticTests.cs:80`. Fix was then re-applied and
  the test returned to green. Script evidence in HANDOFF trace only
  (no regression artifact kept).
- **Full suites after fix re-applied**:
  - Core: 2023 total / 1993 passed / 0 failed / 30 skipped
    (pre-slice baseline 2013/1983/0/30 — delta +10 passed, 0 new
    failures).
  - MCP: 261 total / 250 passed / **11 failed** / 0 skipped — exactly
    the pre-existing 11 attributed in HANDOFF §4. No regression.

### 13.6 Status

- R-07: **REVIEW** preserved — user explicit directive "Keep tickets
  in REVIEW until independently verified". Reconciliation implementation
  landed; awaits consolidated Codex review alongside R-03 and R-08.
- R-08: **REVIEW** preserved — same reasoning.
- R-07/R-08 reconciliation notes in
  `.scratch/research-workbench/remediation/R-07-reconciliation.md`
  and `R-08-reconciliation.md` remain valid; their recommended
  path matches what landed (Option 2, existing enum field, no
  public surface change).

### 13.7 Next action

Present R-03 reconciliation. The R-03 impl (`AttributesToSkip = 0`
+ per-node `Inspect`/`ReparsePointSafety`) demonstrably satisfies
the spec's security intent ("walker refuses to follow any reparse
point"). User instruction: resolve R-03 if the implementation
demonstrably satisfies the original security intent. Resolution
proposal in a following section.

### 13.8 Non-commit posture

- No commit made. The working tree now carries the three production
  edits (plus the two internal ctor overloads) alongside the
  pre-existing uncommitted R-01…R-14 convergence work.
- `Contracts.sha256` and `catalog.json` **stored files** untouched
  by R-07/R-08 — but see §13.9 for why that is not sufficient proof
  of public-contract stability.
- R-06 pause preserved. No blocked ticket started.

### 13.9 Live-regenerated fingerprint audit (correction)

User correction 2026-12-30: "don't regard the unchanged catalog and
fingerprint files as conclusive proof that the public API didn't
change. Codex should independently compare the generated live
fingerprint before and after the slice." Correct.

Running the generator on the current working tree:

```
$ dotnet run --project src/ExHyperV.Core/Contracts/Generator/Generator.csproj -- --check
请在 src/ExHyperV.Core/Contracts/catalog.json 中登记公开成员：
  M:ExHyperV.Research.AllowedValues.AllowsConfirmation(System.String)
exit 1
```

Finding: the live public surface **already differs** from the stored
`catalog.json`. One member is live but unregistered.

Attribution of this drift:

- `git log --oneline -S "AllowsConfirmation" -- src/ExHyperV.Core/`
  points to commit `50aa3b7e feat(research): checkpoint research
  workbench implementation` — the big pre-R-07/R-08 checkpoint.
- My R-07/R-08 slice added three `.WithDiagnostic(...)` chains on
  **existing** public methods, two **internal** ctor overloads, and
  one test file. None of these add a public member. The drift is
  **pre-existing**, not introduced by R-07/R-08.
- The generator fails fast on the first undeclared member, so there
  may be additional drift behind this one. Codex should run the
  check in a loop (register, re-run, repeat) to enumerate the full
  delta.

Operational implication:

- My earlier claim "no public contract change" in §13 was based on
  the stored-file diff — that is insufficient. The correct verdict is
  "R-07/R-08 did not introduce new public surface, but the baseline
  the slice sits on already has drift that catalog.json does not
  reflect".
- This drift is exactly the kind of signal the pending contract
  fingerprint resign + catalog classification pass exists to
  resolve (currently unticketed; recorded as the hard dependency of
  R-16 and the scheduled-companion of R-17). **Correction**: the
  earlier parenthetical ("R-04 contract regeneration / R-06
  public-member classification + fingerprint resign") was wrong.
  R-04 is the preflight-gate-on-create ticket; R-06 is the
  effective-settings-wiring ticket and remains PAUSED by user
  directive. Neither R-04 nor R-06 covers catalog or
  `Contracts.sha256` work. The drift is recorded, not resolved, in
  this slice.
- The generator-check command above is reproducible by Codex and is
  the correct independent-verification surface — not `git diff`
  against `catalog.json` / `Contracts.sha256`.

Memory recorded: `~/.claude/projects/C--sandbox-tools-ExHyperV/memory/feedback_contract_fingerprint_verification.md`.

### 13.11 Codex-prompted real-semantics follow-up (2026-12-30)

Codex returned findings on the R-07 synthetic tests. Four new tests
added to `ResearchErrorDiagnosticTests.cs` pin the real Windows
semantics by holding `run.json` open through a real `FileStream` and
observing what production actually reports.

**Observed contention matrix** (the primary finding, recorded here
rather than in the production code which did NOT change for these
tests):

| Holder's FileShare | Service's failing step | Error text | ErrorKind | **DiagnosticCode** | Retryable? |
|---|---|---|---|---|---|
| `None` | READ open → IOException HR 0x80070020 | `run.manifest.accessDenied: could not safely read…` | AccessDenied | **FileInUse** | Yes |
| `Read` | WRITE `File.Move(overwrite)` → UnauthorizedAccessException | `run.manifest.accessDenied: Access to the path is denied.` | AccessDenied | **AccessDenied** | Yes, but caller cannot tell |
| `Read \| Delete` | WRITE `File.Move(overwrite)` → UnauthorizedAccessException | same as above | AccessDenied | **AccessDenied** | Yes, but caller cannot tell |

**Key findings**:

1. **The `DiagnosticCode` channel is the only machine-readable
   retryability signal, and it is partially correct.** When the OS
   surfaces an `IOException` with HR 0x80070020 at the read step, the
   `CoreErrorClassifier` reads that HR off the attached exception and
   promotes the diagnostic to `FileInUse` even when the surrounding
   catch block pre-labeled the kind as `AccessDenied`. Synthetic
   tests confirmed this path works; the real-held-file test
   `RunWrite_RealHeldManifest_FileShareNone_DiagnosticCodeIsFileInUse`
   confirms real Windows reaches it.

2. **`ErrorKind` and `Error` message are legacy-stale.** Both say
   `AccessDenied` / `run.manifest.accessDenied` even when the
   DiagnosticCode is `FileInUse`. A naive caller keying off these
   fields (instead of DiagnosticCode) will misclassify retryable
   contention as permanent permission denial. **This is a
   consistency/documentation defect, not a correctness defect at
   the authoritative DiagnosticCode layer.** Fixing it is a public
   contract change (message/kind reshape), not a small correction;
   recorded here as a follow-up ticket candidate, not landed.

3. **Write-side contention (holder with `FileShare.Read` but not
   `FileShare.Delete`) is a diagnostic blind spot.**
   `File.Move(overwrite: true)` requires DELETE access on the
   destination; when the holder omits `FileShare.Delete`,
   `MoveFileEx` returns ERROR_ACCESS_DENIED (not
   ERROR_SHARING_VIOLATION). .NET surfaces that as
   `UnauthorizedAccessException`, which the classifier maps to
   `CoreErrorCode.AccessDenied` — identical to a real permanent
   permission failure. **Real callers cannot distinguish temporary
   contention from permanent denial in this case.** Closing this
   gap is an architectural change (probe the holder before move, or
   add a `TryPublish` primitive that distinguishes), tracked
   separately, not fixed in this slice.

4. **`FileShare.Read | FileShare.Delete` holders are also failing**
   the read-write cycle (observed, root cause not yet attributed —
   candidate explanations: .NET's `File.Move(overwrite)` not using
   `MOVEFILE_REPLACE_EXISTING` as naively expected, or an
   interaction with the probe's `GetFileAttributes` call). This is
   recorded as an open investigation, not as a fix target for this
   slice.

5. **Cancellation surface is a single thrown
   `OperationCanceledException`.** *Superseded 2026-12-31 by user
   directive (R-08 corrections): the earlier "either outcome
   accepted" framing was replaced by a single intended contract.*
   The test renamed to
   `RunTransaction_PreCancelledToken_PropagatesOperationCanceledException`
   now strictly asserts `Assert.ThrowsExactlyAsync<OperationCanceledException>`
   and verifies that the persisted manifest state is unchanged
   (still `RunState.Planned`). This matches .NET's
   `CancellationToken` convention and the fact that
   `ResearchRunService`'s catch blocks do not filter
   `OperationCanceledException`.

**Process-local vs cross-process locking** (per Codex R-08 §2):
`ResearchRunTransaction` is explicitly a **process-local** primitive.
Its state table is a static `Dictionary<string, Entry>` of
`SemaphoreSlim` keyed by canonical owned-directory path (see
`src/ExHyperV.Core/Research/Runs/ResearchRunTransaction.cs:14-16`).
Two separate processes targeting the same evidence root receive zero
mutual-exclusion guarantees from this primitive; all cross-process
coordination falls back to the OS filesystem sharing rules
documented in the table above.

**Future ENOCH federation implications**: ENOCH's umbrella
architecture anticipates a broker + per-provider runtime, so
multiple processes writing to a shared evidence root is a real
scenario. The current primitive is insufficient. A cross-process
coordination mechanism (lock file with `FileShare.None`, named
mutex, or sqlite journal) is needed before federation lands. This is
**not** a remediation ticket under the current R-01…R-14 set — it is
a pre-ADR architectural question tracked under the ENOCH migration
scratchpad, awaiting the user's decision on whether to design it as
part of R-05/R-09 (which would involve the file layer) or as a
separate ENOCH-side ADR.

**Status changes from this follow-up**:
- R-07 and R-08 stay REVIEW. The follow-up tests PASS, documenting
  real semantics; no production code changed.
- Three candidate follow-up tickets recorded but not yet filed:
  (a) reshape ErrorKind/message to agree with DiagnosticCode on
  contention; (b) distinguish write-side contention from permanent
  AccessDenied via a design change; (c) ENOCH-federation
  cross-process coordination (pre-ADR).
- No public contract change. No fingerprint update.

**Test results**:

- Core: 2027 total / 1997 passed / 0 failed / 30 skipped — delta +4
  passed over the prior turn's 2023/1993/0/30 baseline.
- MCP: 261 total / 250 passed / 11 failed / 0 skipped — the same
  pre-existing 11, zero new failures.

### 13.12 R-03 TOCTOU prototype — qualification report (2026-12-31)

User directive 2026-12-31: "Prototype the simpler handle-based
Windows filesystem approach first. Demonstrate whether it protects
file, directory and ancestor containment under concurrent mutation.
If it cannot satisfy the accepted threat model, stop and present
alternatives." Done.

**Prototype location**:
`src/ExHyperV.Core/Research/Runs/HandleBasedBundleWalker.cs`.
Internal, not wired into any production path. Measured against
three race regression tests in
`src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchTocttouPrototypeTests.cs`.

**Primitives**:

- `CreateFileW` with `FILE_FLAG_OPEN_REPARSE_POINT |
  FILE_FLAG_BACKUP_SEMANTICS` — opens any entry as-is without
  following reparse points.
- `GetFileInformationByHandleEx(FileAttributeTagInfo)` — reads
  attribute + reparse tag off the handle, not the path.
- `GetFileInformationByHandleEx(FileIdInfo)` — reads the handle's
  `(volume, file-id)` identity for ancestor-swap detection.
- All `LibraryImport`, AOT-friendly,
  `[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]`
  consistent with the rest of `src/ExHyperV.Core/`.

**Test-owned scaffold**:

- Unique temp root per test:
  `%TEMP%\ExHyperV-TOCTOU-<guid>`.
- Deterministic release-gate synchronization via two
  `SemaphoreSlim` handles with 5-second timeouts (so a stuck test
  fails fast rather than hanging CI).
- `TestCleanup` deletes the whole playground root best-effort.

**Qualification results**:

| Race | Scenario | Prototype verdict | Qualification |
|---|---|---|---|
| File-swap | `manifest.json` deleted and replaced with a symlink to `outside-target.txt` mid-walk | `RefusedReparsePoint` | **PASS** |
| Directory-swap | `subdir/` deleted (recursive) and replaced with a junction to `outside-dir/` mid-walk | `RefusedReparsePoint` | **PASS** |
| Ancestor-swap | `bundle-path/` renamed away, decoy `bundle-path/` rename'd into its slot mid-walk | `RefusedAncestorSwapped` (at least one entry; no `Hashed` on `decoy.txt`) | **PASS** |

All three pass. Full Core suite: 2030 total / 2000 passed / 0
failed / 30 skipped. +3 from the prior turn's 2027.

**Prototype depth** (per codebase-design seam discipline):

- **Interface**: one function,
  `WalkAsync(root, beforeEntryOpen?, cancellationToken)`, returning
  `IReadOnlyList<EntryResult>`.
- **Implementation**: ~200 lines including interop. No public API
  expansion.
- **Test seam**: the `beforeEntryOpen` callback is the sole
  instrumentation surface and is nullable (null in any real
  production wiring). Tests inject mutators here.

**Residual gaps the prototype does NOT close** (honest reporting):

1. **Enumeration itself is still path-resolved.**
   `Directory.EnumerateFileSystemEntries(root, "*",
   AllDirectories)` resolves paths; the prototype only does
   handle-based open on each entry. If an ancestor is swapped
   BEFORE enumeration begins, the walker enumerates the WRONG
   tree, and the per-entry ancestor-identity check won't help
   because the root ID captured at start already references the
   wrong inode. The ancestor-swap test triggers mutation AFTER
   enumeration starts, so this gap is not exercised by the
   current qualification.
2. **Intermediate ancestor swap.** The identity check compares
   only the bundle root's `(volume, file-id)`. A rename of an
   ancestor further up the path (e.g. the parent of the
   playground) isn't detected unless the bundle root itself gets
   replaced. Realistic concern depends on whether the evidence
   root sits under a path that any other actor can rename.
3. **Re-open-per-entry cost.** For each enumerated entry the
   walker re-opens the root to compare identity. O(entries) extra
   syscalls. Fine for a prototype; production would want a
   smarter cadence (periodic check, or handle-relative open via
   NtQueryDirectoryFile to avoid the issue entirely).
4. **Enumeration-time race window.** Between the walker's
   `CreateFileW(root)` and its `Directory.EnumerateFileSystemEntries(root)`
   calls, the path can be swapped. Closing this would require
   `NtQueryDirectoryFile` (handle-relative enumeration), which
   is NT-level territory this prototype explicitly chose not to
   open.

**Recommendation**:

The .NET-handle approach **qualifies** for the three concrete race
scenarios the user listed, within the honest-reporting constraints
above. If the user accepts the residual gaps (realistic given
ENOCH's single-authoritative-writer trajectory under R-19), the
path is:

- Leave this prototype as-is (internal, not production-wired).
- Codex independently qualifies the test fixtures, the
  interop correctness, and the adequacy of residual-gap coverage.
- On concurrence, migrate `SafeBundleInventory` to a
  handle-based implementation under the existing seam (no
  public API change expected).
- Full R-03 regression suite plus the three new tests runs as
  the acceptance gate.

If the residual gaps are unacceptable (e.g., multi-tenant
evidence roots where ancestor rename is a realistic threat), the
NT-level alternative in
`investigations/R-03-tocttou-design.md` §3 (NtQueryDirectoryFile +
NtCreateFile with `RootDirectory = parent_handle`) is the next
step; this prototype is then a stepping-stone rather than the
final design.

**Status unchanged**: R-03 remains REVIEW. The prototype does not
move the ticket; it provides qualification evidence for the
consolidated Codex review.

**Non-commits**: No public contract change (verified by generator
rerun — same pre-existing `AllowsConfirmation` drift, no new
undeclared members). No fingerprint update. No commit.

### 13.13 ORACLE 2026-12-31 consolidated-review corrections

ORACLE's consolidated R-03/R-07/R-08 review returned findings that
needed the smallest production corrections. Applied under Matt
Pocock TDD (red-then-fix per correction):

#### R-03 corrections
- Prototype's misleading `Hashed` verdict renamed to
  `AllowedForHashing` — the walker inspects a handle; it does NOT
  hash. Tests updated to the new name.
- Unused `isDirectoryExpected` parameter removed from
  `OpenNoFollow`.
- New qualification test
  `IntermediateAncestorSwap_PreStagedByAttacker_WalkerCannotDistinguish_KnownGap`
  pins the uncovered boundary explicitly. The walker's
  root-identity check compares only the bundle-root inode; an
  intermediate-ancestor swap that leaves it intact is undetected.
- STOP-AND-PRESENT (per ORACLE's directive): the .NET-handle
  prototype closes three of ORACLE's four boundaries (root
  ancestor, directory/file links, content open) but cannot close
  the intermediate-ancestor boundary with the `LibraryImport`
  surface it uses. Three options (A migrate with gap documented;
  B escalate to NT-level `NtQueryDirectoryFile`; C hold until
  R-19's architectural mitigation lands) presented in
  `investigations/R-03-tocttou-design.md` §9. No
  `SafeBundleInventory` production code changed in this slice.

#### R-07 corrections
- New real-semantics test
  `RunWrite_RealHeldManifest_FileShareReadDelete_DiagnosticIsRecorded`
  covers the complementary write-side sharing mask
  (`FileShare.Read | FileShare.Delete`) and pins whichever
  diagnostic code production actually produces.
- New preservation test
  `RunWrite_RealHeldManifest_PreservesPersistedBytes_UntilRetry`
  reads manifest bytes before the failing publish, asserts byte-
  identical during failure, asserts `.writing` staging cleaned up,
  then confirms post-release retry commits new bytes.
- New production correction in
  `ResearchLabService.CreateAsync`: when the final Provisioned
  manifest publication fails after successful disk+VM creation,
  the service runs ownership-checked compensation
  (`CompensateForUnpublishablePlan`): destroy the VM by GUID
  (from the just-returned `LabResourceBinding`), delete the disk
  by canonical path, then best-effort write an Errored manifest
  so GetAsync surfaces the failure. The ownership predicate is
  self-evident: both identities come from the just-completed
  backend calls within the same `CreateAsync` invocation. On
  `OperationCanceledException` during final publish, compensation
  runs with `CancellationToken.None` (not leaking Hyper-V state is
  more important than honoring a late cancel) and the exception
  rethrows.
- Two new lab-service tests pin the compensation and its
  ownership-bounded scope:
  `Create_FinalManifestWriteFails_CompensatesByDestroyingCreatedResources`
  and `Create_FinalManifestWriteFails_CompensationOnlyTouchesResourcesThisCallCreated`.
- Existing `LabWrite_InterruptedAfterProvisioningPreservesReadablePlan`
  updated: asserts compensation now runs (VM destroyed, disk
  deleted) while manifest bytes remain preserved.

#### R-08 corrections
- Existing strict cancellation test
  `RunTransaction_PreCancelledToken_PropagatesOperationCanceledException`
  tightened to compare **raw manifest bytes** before/after
  cancellation (not just state) and assert staging-file count
  unchanged.
- New test
  `RunTransaction_CancellationBeforeCommit_ManifestBytesUnchanged`
  pins the pre-commit cancellation observable contract (bytes
  equal → not committed).
- New test
  `RunTransaction_SuccessfulCommit_ManifestBytesChanged_AndStateAdvanced`
  pins the inverse: successful commit advances bytes and state.
  Together these two tests give callers a byte-level channel to
  distinguish "committed" from "never committed".
- Process-local transaction model preserved; no R-19 federation
  coordination introduced in this slice.
- Commit point in `AtomicResearchManifest.PublishAsync` is
  `File.Move(staging, manifest, overwrite: true)`. All
  `ThrowIfCancellationRequested` checks sit BEFORE this call. No
  post-commit cancellation check exists (no code runs between
  File.Move and the method's return point).

#### Contract (pending inventory)
- Created `.scratch/research-workbench/pending-contract-inventory.md`
  recording `Lab.DiskGiB` property + constructor + Deconstruct
  changes, plus the pre-50aa3b7e carried-forward
  `AllowsConfirmation` drift. No `catalog.json` or
  `Contracts.sha256` update; those remain gated on the final
  resign pass with independent security review.

#### Diagnostic label registration
- `CompensateForUnpublishablePlan` added to the Research
  workbench vocabulary in `LogRecord.Labels.cs` so
  `AllDiagnosticCallSitesResolveToRegisteredLabelsWithoutSilentOtherFallback`
  stays green.

#### Test results
- Core: **2037 total / 2007 passed / 0 failed / 30 skipped** (+7
  vs the prior 2030/2000/0/30 prototype-qualification baseline).
- MCP: **261 / 250 / 11 / 0** — same pre-existing 11 failures
  carried forward.
- Generator `--check`: **same** `AllowsConfirmation` entry; no
  new undeclared member introduced by this slice's edits.

#### Status
- R-03, R-07, R-08 all **remain REVIEW** awaiting independent
  qualification by Codex of the applied corrections.
- No commits, pushes, merges. No fingerprint update. No new
  downstream tickets started.

### 13.15 ORACLE 2026-12-31 bounded follow-up (Option B, R-07 failure handling, R-08 finalization boundary)

Per user directive 2026-12-31 (second pass): "Proceed with the
final bounded R-03 investigation using Option B. … For R-07,
verify compensation failure handling and recoverability when
cleanup itself fails. For R-08, verify the evidence finalization
commit-marker and receipt-calculation boundary separately from
run-manifest publication. … Prepare one focused independent
verification package for Codex."

#### R-03 Option B bounded feasibility prototype
- New non-wired prototype
  `src/ExHyperV.Core/Research/Runs/HandleRelativeNtBundleWalker.cs`
  demonstrates `NtCreateFile` with `OBJECT_ATTRIBUTES.RootDirectory`
  for TRULY handle-relative opens. Surface is
  `OpenDirectoryByPath` + `OpenChild(parent, name, asDirectory)`
  only; single-component name enforcement refuses nested paths.
- New feasibility tests (`ResearchTocttouPrototypeTests`, all green):
  `HandleRelativeNt_OpenChild_ByHappyPath_ReturnsOpenedVerdict`,
  `HandleRelativeNt_OpenChild_RefusesNestedPathSeparators_EnforcesSingleComponent`,
  `HandleRelativeNt_PostSwapOpen_StillResolvesAgainstCapturedHandle_ValidatesDefenseInDepth`,
  and the MECHANISM DISCOVERY test
  `IntermediateAncestorSwap_IsBlockedByWindows_WhileAnyChildHandleIsHeld_MechanismDiscovery`.
- **Key finding**: Windows refuses to rename an intermediate
  ancestor while any descendant handle is open. The Option A
  walker's "gap" is theoretical on current NTFS semantics — the
  OS directory lock closes it as long as a bundle descendant
  handle is held continuously.
- Design doc updated with §10 "Option B bounded feasibility —
  2026-12-31 (second pass)". Revised recommendation: hold today
  (C), migrate to Option B at R-19's landing (not because R-19
  makes it necessary, but to harden against future kernel changes
  and non-NTFS filesystems).
- **Neither prototype is wired into production.** No
  `SafeBundleInventory` production code changed.

#### R-07 compensation failure handling (expanded)
- `CompensateForUnpublishablePlan` in `ResearchLabService.cs`
  now preserves `Resources = binding` on the Errored-state Lab
  so the VM GUID and canonical disk path survive in the
  manifest even when compensation itself partially fails.
  This is the orphan-identity trail an operator needs.
- Three new lab-service tests pin the recoverability
  contract when compensation refuses:
  `Create_CompensationVmDestroyFails_FailEnvelopeIdentifiesOrphanedVm`,
  `Create_CompensationDiskDeleteFails_FailEnvelopeIdentifiesOrphanedDisk`,
  `Create_CompensationFullyFails_ErroredManifestPreservesBothOrphans`.
- StubBackend extended with `FailOnVmDestroy` / `FailOnDiskDelete`
  flags (test-only); no public contract change.

#### R-08 evidence finalization commit-marker + receipt boundary
- Five new tests in `ResearchEvidenceServiceTests` pin the
  **evidence** finalization boundary separately from run-manifest
  publication:
  `Finalize_CommitMarker_IsAbsentBeforeAndPresentAfterSuccess`,
  `Finalize_ReceiptManifestSha256_EqualsOnDiskCommitMarkerHash`,
  `Finalize_WriterReturnsFail_CommitMarkerAbsent_SecondCallCanRetry`,
  `Finalize_WriterSucceeds_ReceiptCalcFailureIsObservable_CommitMarkerStays`,
  `Finalize_PreCommitCancellation_CommitMarkerNeverAppears`.
- Commit point documented: `File.Move(writingPath, manifestSha256Path)`
  in `ResearchEvidenceBundleWriter.WriteManifestSha256Async`.
  `manifest.sha256`'s presence on disk is the single
  file-system commit signal.
- Observability contract: after writer-success but receipt-fail,
  subsequent `FinalizeAsync` returns Conflict +
  `evidence.finalize.alreadyFinalized` — a second call tells the
  caller whether the first Fail-returning call committed.
- No production code changed for R-08 — the existing commit
  sequence already satisfies the contract; the tests pin it so
  future refactors cannot regress it.

#### Diagnostic label registration
- No new label registration this slice (the
  `CompensateForUnpublishablePlan` label from the previous slice
  remains registered).

#### Test results
- Core: **2,049 total / 2,019 passed / 0 failed / 30 skipped**
  (+12 vs the prior 2,037/2,007/0/30). Delta breakdown:
  R-08 +5, R-07 +3, R-03 +4.
- MCP: **261 / 250 / 11 / 0** — same pre-existing 11 failures.
- Generator `--check`: unchanged (same `AllowsConfirmation`
  carried-forward drift; no new undeclared member introduced).

#### Status
- R-03, R-07, R-08 **remain REVIEW** awaiting Codex's independent
  qualification of this expanded slice.
- No commits, pushes, merges, fingerprint changes, or new
  downstream tickets started.

### 13.14 Freeze posture for Codex consolidated review

Per user recommendation 2026-12-30: freeze the current snapshot for
Codex's consolidated R-03/R-07/R-08 review.

- Files touched by R-07/R-08 reconciliation
  (`ResearchRunService.cs`, `ResearchEvidenceService.cs`,
  `ResearchCompletionStore.cs`,
  `Regression/Core/Research/ResearchErrorDiagnosticTests.cs`)
  will not be edited again until Codex's findings arrive.
- `R-03`, `R-07`, `R-08` remediation notes under
  `.scratch/research-workbench/remediation/` will not be edited
  further until review.
- R-06 is a user-flagged candidate for the next Claude development
  task, **but is NOT yet explicitly authorized**. R-06 remains
  PAUSED; I will not start it without explicit authorization and
  not while Codex is reviewing its touch-adjacent files.

### 13.16 Second 2026-12-31 slice — R-07/R-08/R-03/R-06 (pause lifted)

User directive (2026-12-31 second): accept ORACLE's latest bounded
verdicts and proceed with R-07 ownership+retention, R-08 post-commit
receipt-failure correction, R-03 static-link qualification record +
R-20 separation, and lift the R-06 pause with a vertical slice.

#### R-07 — ownership validation + disk retention
- Production: `ResearchLabService.CompensateForUnpublishablePlan`
  reworked to destroy the VM first, reuse
  `backend.VerifyOwnershipAsync` (with `allowMissing: true`) before
  deleting the disk, and retain the disk whenever VM destroy fails —
  a disk still attached to a live VM must not be deleted. The Fail
  envelope surfaces both orphan identities (VM GUID + disk path)
  plus any recovery-manifest-write failure, in an envelope reason
  string the caller parses.
- Four new tests + one revised existing test pin the contract:
  `Create_CompensationVmDestroyFails_DiskRetained_FailEnvelopeIdentifiesBothOrphans`,
  `Create_Compensation_ReusesOwnershipValidationBeforeDiskCleanup`,
  `Create_Compensation_OwnershipCheckFailure_SkipsDiskDelete`,
  `Create_CompensationAndRecoveryManifestBothFail_FailEnvelopeReportsBothFailures`,
  updated `Create_CompensationFullyFails_ErroredManifestPreservesBothOrphans`.
- StubBackend extended with `FailOnVerifyOwnership`,
  `OwnershipChecks` (list), and `DiskDeleteCalls` (list) so tests
  can pin "disk delete was never attempted".

#### R-08 — corrected post-commit receipt-failure regression
- New test `Finalize_PostCommitReceiptFailure_LeavesCommitMarker_AndRecoversThroughVerify`
  replaces the earlier vacuous test of the same intent. Uses a
  `CommitAndLockWriter` wrapper that delegates to the real
  `ResearchEvidenceBundleWriter` (so `manifest.sha256` commits
  via its `File.Move`), then holds a `FileShare.None` handle on
  the committed marker. The service's subsequent SHA-256 read
  (which requests `FileShare.Read`) hits
  ERROR_SHARING_VIOLATION → `ApiErrorKind.AccessDenied`. Asserts:
  Fail envelope; commit marker IS on disk; recovery through
  `service.VerifyAsync` returns `ChecksumVerified = true`; a
  subsequent `FinalizeAsync` refuses with Conflict +
  `evidence.finalize.alreadyFinalized`.
- No production code change — the existing commit sequence
  satisfies the contract; the new test pins it accurately.

#### R-03 — static-link qualification record + R-20 separation
- Appended "2026-12-31 Static-link remediation — independently
  qualified" section to `remediation/R-03-reconciliation.md`
  documenting what is qualified now and what is NOT
  (concurrent-mutation hardening).
- Filed new backlog ticket
  `remediation/R-20-concurrent-mutation-hardening.md` (P3) with
  four explicit limitations named, five regression test
  requirements, and rationale for the P3 rating.
- Neither prototype wired into production. Shipping walker
  unchanged. Master README lists R-20 as a new BACKLOG P3 entry.

#### R-06 — effective-settings wiring (first vertical slice)
- Pause LIFTED by user directive 2026-12-31 (second).
- New internal types in
  `src/ExHyperV.Core/Research/Settings/ResearchSettingsAccessor.cs`:
  `IResearchSettingsAccessor` + `ResearchSettingsAccessor`. Both
  `internal`; `InternalsVisibleTo` already covers every in-process
  caller.
- New internal constructor
  `ProfileResolver(IResearchProfileStore, IResearchSettingsAccessor)`
  reads one snapshot per `ResolveAsync` and threads it through
  composition, validation and `ProfileSettingsApplier`.
- DI in `src/ExHyperV.Mcp/Program.cs` registers the accessor and
  wires `ProfileResolver` through the accessor-backed constructor.
- Five regression tests in
  `ResearchSettingsWiringTests.cs` pin the five acceptance
  criteria from the ticket.
- Decision recorded in `.scratch/research-workbench/decisions.md`
  section "R-06 — Per-operation effective-settings snapshot
  (2026-12-31)".
- Diagnostic labels `GetCurrentAsync` and `ResearchSettingsAccessor`
  added to `LogRecord.Labels.cs`.

#### Test results
- Core: **2,057 total / 2,027 passed / 0 failed / 30 skipped**
  (+8 vs the prior 2,049/2,019/0/30). Delta: R-07 +3, R-06 +5.
  R-08 delta is net-zero (one existing test renamed/rewritten).
- MCP: **261 / 250 / 11 / 0** — same pre-existing 11 failures.
- Generator `--check`: unchanged (single
  `AllowsConfirmation` carried-forward drift; no new undeclared
  member introduced; the new accessor types are `internal`).

#### Status
- R-03, R-07, R-08, R-06 all **remain REVIEW** awaiting Codex's
  independent qualification of this slice.
- No commits, pushes, merges. No fingerprint changes. No new
  downstream tickets started (R-20 was filed as backlog under
  R-03's separation, not as a new work ticket).

### 13.17 Third 2026-12-31 slice — R-06 inventory follow-up

User directive (2026-12-31 third): "Continue R-06 beyond the
first ProfileResolver vertical slice... Inventory every settings
consumer. Complete effective-settings propagation through the
remaining eligible consumers." ORACLE in its third-pass review
had separately qualified R-07 / R-08 / R-03 / R-20 as CONFIRMED,
so this slice strictly advances R-06.

#### Inventory

Every production consumer of `ResearchSettings` was inventoried
against the two setter surfaces currently exposed by
`IResearchSettingsService` (`SetSafetyOverrideAsync` and
`SetAllowedValuesAsync`). Result: `ProfileResolver` is the ONLY
consumer today that reads a field whose value those setters
mutate. Every other consumer (`ResearchLabService`,
`ResearchRunService`, `ResearchEvidenceService`,
`ResearchCompletionStore`, `HashMetadataAdapter`) reads only
`Paths.*` or `Limits.*` — neither has an MCP-exposed setter, so
migrating them changes zero user-observable behaviour while
widening the regression surface. They stay on the
frozen-settings constructor, which is the documented policy in
`decisions.md` section "R-06 — Per-operation effective-settings
snapshot (2026-12-31)". The full inventory table lives in
`.scratch/research-workbench/codex-next-session-handoff.md`
under "2026-12-31 (third) — R-06 remaining consumers migrated".

#### Acceptance-gap tests (net +3, all green)

Three new tests in
`src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchSettingsWiringTests.cs`:

- `ResolveAsync_SurfacesAccessorFailure_WithoutCrashingOrFallingBackToDefaults`
  — acceptance criterion "invalid or unreadable settings
  handling". Writes malformed JSON to the safety overlay file,
  asserts the resolver returns Fail with a settings-layer error
  code (not a silent `ResearchSettings.Default` fallback).
- `ProductionDi_WiresProfileResolverThroughAccessor_NotFrozenSettings`
  — acceptance criterion "production DI propagation". Builds a
  `ServiceCollection` mirroring `src/ExHyperV.Mcp/Program.cs`,
  resolves the three R-06 types end-to-end, writes an overlay
  via the service, reads it back via the accessor, and confirms
  the DI-resolved resolver observes the write.
- `Inventory_OnlyProfileResolverReadsOverlayControllableFields_FromProductionCode`
  — inventory pin. Scans every `.cs` under
  `src/ExHyperV.Core/Research/**` for reads of
  `Safety.GetSeverity` or `Enums` outside the already-migrated
  resolver path; red means a new consumer grew an
  overlay-controllable read and must migrate.

#### Test results

- Core: **2,060 total / 2,030 passed / 0 failed / 30 skipped**
  (+3 vs the prior 2,057/2,027/0/30).
- MCP: **261 / 250 / 11 / 0** — same pre-existing 11 failures.
- Generator `--check`: unchanged (same `AllowsConfirmation` entry;
  no new accessor types, no new public surface; this slice is
  test-only on the production side).

#### R-05 and R-09

- R-05 (baseline image ownership) depends on R-01 + R-04 + R-06.
  R-01 and R-04 are VERIFIED; R-06 is REVIEW. R-05 stays
  **BACKLOG** until R-06 VERIFIED.
- R-09 (per-lab transaction + checkpoint-cap reservation)
  depends on R-01 + R-06 + R-07. R-06 and R-07 both REVIEW.
  R-09 stays **BACKLOG** until both VERIFIED.
- Neither is eligible to start; R-17 through R-20 remain
  deferred per the user directive.

#### Status
- R-06 remains **REVIEW** — third-slice qualifier checklist
  appended to `codex-next-session-handoff.md` for Codex.
- No commits, pushes, merges, fingerprint changes. No new
  tickets filed.

### 13.18 Fourth R-06 slice — enforcement wiring (2026-12-31)

User directive 2026-12-31 (fourth) accepted ORACLE's R-03 /
R-07 / R-08 VERIFIED findings and pushed back on the third
slice's "inventory came up empty" conclusion. The correct
read is: enforcement must flow from effective settings
regardless of whether a specific setter is currently exposed
through MCP. Four enforcement corrections landed + eight
regression tests.

#### Corrections
1. **Checkpoint cap** (`ResearchLabService.CreateCheckpointAsync`)
   reads `MaxCheckpointsPerLab` from a per-operation snapshot
   loaded via `IResearchSettingsAccessor` before any backend
   call.
2. **Adapter input-size cap**
   (`HashMetadataAdapter.RunAsync`) reads
   `MaxAdapterInputBytes` from a per-operation snapshot
   before the hash stream is opened. Profile-level tightening
   is enforced by the existing
   `ProfileSettingsApplier.ApplyTightenOnly` (global is the
   ceiling; tighten-only).
3. **`research_profile_get`**
   (`ResearchProfileTools.Get`) re-validates the fetched
   profile against
   `IResearchSettingsService.LoadAsync`'s current snapshot
   so overlay promotions reach direct profile-get without a
   restart.
4. **Overlay failure contract** (`ResearchSettingsLoader`)
   now catches `IOException` and
   `UnauthorizedAccessException` in all three overlay
   readers and returns Fail with a settings-layer dotted
   code (`settings.{safety,limits,allowedValues}.read.failed`).
   Cancellation is untouched and continues to propagate as
   `OperationCanceledException`.

#### Regression tests (11 total, all green)

All eleven live in a new dedicated file:
`src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchSettingsEnforcementTests.cs`.
Mapping to directive T1-T8:
- T1: `CheckpointCap_Of1_RejectsSecondCheckpoint_BeforeBackendInvocation`
- T2: `AdapterInputCap_Of4Bytes_Rejects8ByteFixture_BeforeCollection`
- T3: `ProfileTightening_CannotLoosenGlobalRestriction_RefusesWithLoosenError`,
      `ProfileTightening_CanTightenGlobalRestriction_AndCapAppliesToAdapter`
- T4: `OverlayChange_ObservedByNextOperation_WithoutProcessRestart`
- T5: `SingleCheckpointOperation_ReadsAccessorExactlyOnce`
- T6: `ProfileGet_ObservesEffectivePolicy_Through_AccessorBackedRevalidation`
- T7: `MalformedOverlay_FailsPredictably_NoSilentFallback_Checkpoint`,
      `LockedOverlay_FailsPredictably_NoSilentFallback_Checkpoint`,
      `CancelledToken_PropagatesCancellation_NoSilentFallback_Checkpoint`
- T8: `ProductionDi_CheckpointService_ObservesOverlayWrite_ThroughAccessor`

#### Test results (actual)
- Core: **2,071 / 2,041 / 0 / 30** (+14 vs 2,057/2,027).
- MCP: **261 / 250 / 11 / 0** — same pre-existing 11 failures.
- Generator `--check`: unchanged (only pre-existing
  `AllowsConfirmation`).
- Diagnostic labels test: green (no new labels introduced).

#### Status
- R-03, R-07, R-08 **VERIFIED** (within their qualified
  scopes) by ORACLE 2026-12-31. R-20 remains deferred with
  documented limitations.
- R-06 remains **REVIEW** — fourth-slice qualifier
  checklist appended to `codex-next-session-handoff.md`
  for Codex.
- **No commits, pushes, merges, fingerprint changes.**
- Local checkpoint commit request: PENDING user approval
  (per directive: "Request approval for local checkpoint
  commits after qualification").
