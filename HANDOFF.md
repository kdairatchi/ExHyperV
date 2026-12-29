# HANDOFF — Research Workbench, T10d in flight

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
   Core +~10 tests, 0 new failures; MCP +3 tests, 0 new failures.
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

Expected deltas against pre-T10d baselines:
- Core: +~10 tests, same 0 failed, same 30 skipped (±2 if the host
  cannot create junctions for the reparse-point tests — they go
  Inconclusive).
- MCP: +3 tests, same 11 pre-existing failures, 0 new failures.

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

## 11. Single next action

Run the two commands in section 9's "Full-suite reconciliation" block to
produce a fresh T10d-inclusive pass/fail summary. Only after that passes,
invoke `mattpocock-skills:code-review` for the two-axis gate that closes
Issue 10.
