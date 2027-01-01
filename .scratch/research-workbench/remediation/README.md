# Research workbench remediation worklist

Source reviews:
- `.scratch/research-workbench/review-claude.md` — 15 CONFIRMED
  findings from the exported Claude code-review.
- `.scratch/research-workbench/review-oracle.md` — ORACLE independent
  verification: 9 confirmed, 7 partially confirmed, findings 2 and 8
  consolidated, NEW-001 added.

Status vocabulary: **BACKLOG** · **READY** · **IMPLEMENTING** ·
**REVIEW** · **VERIFIED** · **BLOCKED** · **PAUSED**.

> A ticket is READY when every ticket in its *Depends on* column is
> VERIFIED. All other dependents stay BACKLOG. An IMPLEMENTING ticket
> whose dependencies regress is moved to BLOCKED.

The expanded remediation specifications in this directory are a
qualification worklist, not the numbered product implementation issues
described in `docs/agents/issue-tracker.md`. Their status source of truth
is the master table below; product stories continue to live under
`.scratch/research-workbench/issues/`.

## Constraints

- **Do not close Issue 10** while R-01…R-14 are open; R-15 attributes
  the remaining 11 MCP failures and is the last gate.
- **Do not start T12** (manual handoff descriptors) until R-15 is
  VERIFIED.
- **Preserve checkpoint `50aa3b7e`.** It is the parent of the authorized
  local R-01 commit. R-02 and later changes remain in the worktree.
- **R-06 pause lifted 2026-12-31** by explicit user instruction after
  R-03 / R-07 / R-08 corrections landed. First vertical slice
  (ProfileResolver via `IResearchSettingsAccessor`) is in REVIEW
  awaiting independent qualification. The third-slice inventory
  (`codex-next-session-handoff.md` 2026-12-31 (third)) establishes
  that NO other production consumer reads an overlay-controllable
  field today, so the resolver path covers the full effective
  production surface; a new `Inventory_OnlyProfileResolverReadsOverlayControllableFields_FromProductionCode`
  test pins this. See `decisions.md` "R-06 — Per-operation
  effective-settings snapshot (2026-12-31)".
- Ticket files track design, test evidence and independent review.

## Master worklist

| ID | Title | Claude ↔ ORACLE source | Priority | Depends on | Status |
|---|---|---|---|---|---|
| R-01 | Canonical run/lab identity and ownership policy | #3, #4 | P0 | — | **VERIFIED** |
| R-02 | Manifest-entry containment in the evidence verifier | #1 | P0 | R-01 | **VERIFIED** |
| R-03 | No-follow bundle inventory (writer + verifier) | #2 + #8 (one defect per ORACLE) | P0 | R-01 | **VERIFIED** (static-link class only) |
| R-04 | Enforce host preflight before provisioning | NEW-001 | P0 | R-01 | **VERIFIED** |
| R-05 | Baseline image ownership and identity binding | #5 (partial) | P1 | R-01, R-04, R-06 | **REVIEW** |
| R-06 | Effective-settings wiring reaches consumers | #15 (partial) | P1 | — | **VERIFIED** |
| R-07 | Atomic manifest publication for runs and labs | #14 (both sinks) | P1 | R-01 | **VERIFIED** |
| R-08 | Per-run read-check-write transaction | #13 | P1 | R-01, R-07 | **VERIFIED** |
| R-09 | Per-lab transaction and checkpoint-cap reservation | #11 | P1 | R-01, R-06, R-07 | **REVIEW** |
| R-10 | Partial teardown becomes retryable | #9 | P1 | R-01, R-07, R-09 | BACKLOG |
| R-11 | Write-once completion publication | #7 (partial) | P1 | R-01, R-07 | **VERIFIED** |
| R-12 | Cancellation records terminal state + completion | #10 (partial) | P1 | R-08, R-11 | **VERIFIED** |
| R-13 | Lab restore reconciles observed VM state | #12 (partial) | P2 | R-07, R-09 | BACKLOG |
| R-14 | Stable digest inventory + inner/outer cross-check | #6 | P1 | R-03, R-11 | **VERIFIED** |
| R-15 | Release-evidence qualification sprint | ORACLE §6 | P0 (gate) | R-01…R-14 | BACKLOG |
| R-16 | Dedicated MCP tool handlers consult the policy gate | prior-turn audit + Spec-axis review; promoted by user decision 2026-12-30 | P1 | Fingerprint resign, catalog classification | BACKLOG |
| R-17 | Diagnostic message + ErrorKind alignment on manifest contention | Codex R-07 follow-up 2026-12-30 | P2 (future improvement) | Fingerprint resign, catalog classification | BACKLOG |
| R-18 | Distinguish write-side contention from permanent AccessDenied | Codex R-07 follow-up 2026-12-30 | P2 (future improvement) | R-05 design, ADR | BACKLOG |
| R-19 | ENOCH-federation cross-process evidence writer coordination | Codex R-08 follow-up 2026-12-30 | P0 **for ENOCH federation only**, non-blocking for ExHyperV standalone | ENOCH broker ADR | BACKLOG |
| R-20 | Concurrent-mutation hardening for bundle inventory (TOCTOU) | R-03 reconciliation 2026-12-31 (separated from R-03's static-link class) | P3 | R-19 (narrows scope); no public-contract dep | BACKLOG |

R-01 passed independent verification and is in local commit `bd6e827a`.
R-02, R-04, R-11, R-12 and R-14 passed independent review and their
focused regression tests. **R-03 (static-link class only), R-07 and R-08
passed independent ORACLE verification 2026-12-31** — see
`codex-next-session-handoff.md` for the four-area confirmation. The
concurrent-mutation class separated from R-03 is tracked as R-20
(BACKLOG P3) with documented limitations. R-06 is in active REVIEW
after the multi-consumer migration slice (in progress 2026-12-31 fourth).
R-10, R-13 and R-15 are blocked by dependencies. The 11
checkpoint MCP failures and live Hyper-V qualification remain open. See the
[R-01 review](review-r01.md) and the
[decision record](../../../docs/adr/0002-canonical-research-identity-and-ownership.md).

### 2027-01-01 ORACLE closure corrections on R-05 and R-09 — canonicalisation + operation-specific reservations

ORACLE's second-pass verdict kept both tickets in REVIEW and named the
remaining closure blockers: R-05 needed a canonicalise-once baseline
path with a noncanonical-persisted-path regression, plus Lab
documentation correcting the bound-hash scope; R-09 needed
operation-specific reservation tracking in place of the earlier
count-based inference (which still auto-released on
name/count drift) with coverage for unrelated arrivals, late
completion, multiple outstanding ops, re-list exceptions and service
re-instantiation.

**R-05 closure:**
- `CheckBaseImageBounds` now begins with a `Path.GetFullPath`
  idempotence check — a persisted value that is not byte-identical to
  its own canonical form is refused with `lab.baseImagePath.notCanonical`
  at Create, before the approved-root check, the reparse walk, the
  preflight read, the hash recomputation, or any backend call.
- `Lab.BaseImagePath` XML docs updated to make the canonicalise-once
  contract and the "refuse and re-plan" recovery path explicit.
- `Lab.BaseImageBoundHash` XML docs updated to spell out the bounded
  scope (header + size, O(KB)) and explicitly disclaim full-file
  identity and race-proof integrity.
- New regression `Create_RefusesNoncanonicalPersistedBaseImagePath`
  plants a traversal-laden path in the manifest and asserts refusal
  with zero backend calls.

**R-09 closure:**
- The process-local reservation ledger changed from
  `ConcurrentDictionary<string, int>` (count-based) to
  `ConcurrentDictionary<string, ConcurrentDictionary<Guid, PendingCheckpointReservation>>`
  (operation-specific). Each reservation carries a service-minted
  `OperationId`, a diagnostic `Name` and a `RequestedAtUtc` stamp —
  `Name` is diagnostic only and never drives release.
- Reservations are now **established before** `backend.CreateCheckpointAsync`
  submission and released only on authoritative evidence for THAT
  specific operation: a concrete success Guid, or a deterministic
  non-OutcomeUnknown failure. OutcomeUnknown, backend throws, and any
  follow-up reconciliation failure **preserve** the reservation.
- Removed the swap-to-success-by-name-match branch on OutcomeUnknown
  (an unrelated arrival could steal attribution).
- Removed the opportunistic "observed above reserved" count-based
  auto-release on entry.
- Restart behavior is documented: reservations are process-local,
  lost on service re-instantiation — capacity re-opens by design.
  Durable reservation state would require a file-backed ledger
  colocated with the lab manifest; not in scope for this closure.
- New regressions in `ResearchLabTransactionTests`:
  - `OutcomeUnknownCreate_DoesNotSwapToSuccessByLateNameMatch`
  - `TwoOutcomeUnknowns_AccumulateReservationsAgainstCap`
  - `CreateCheckpoint_BackendThrow_PreservesReservation`
  - `ServiceReinstantiation_ForgetsReservations_ByDesign`

**Cumulative qualification after closure:**
- Focused `ResearchBaseImageBindingTests` + `ResearchLabTransactionTests`:
  **23 / 23 / 0** (0 fail, 0 skip).
- Full Core: **2094 / 2064 / 0 / 30** (+5 new tests vs prior 2089
  baseline; zero regressions; same 30 opt-in Hyper-V skips).
- Full MCP: **263 / 252 / 11 / 0** — same pre-existing 11 failures
  (catalog/contract-review/localization), none touched by this closure.

Working-tree only at this point. Branch tip remains `700107f2`; no
commit, no push, no fingerprint change, no contract change. Both
tickets stay in **REVIEW** pending independent qualification.

### 2027-01-01 ORACLE feedback on R-05 and R-09 — first-pass corrections

ORACLE returned partially-confirmed verdicts on both tickets at
`700107f2`, keeping them in REVIEW and flagging six corrections
(three per ticket, all P0 or P1). All six were implemented in the
working tree ahead of any new commit:

**R-05 ORACLE P0 corrections:**
- Ancestor-aware ownership check: `CheckBaseImageBounds` now walks
  every ancestor component via
  `ReparsePointSafety.EnsureNoReparseAncestors`. A file beneath a
  symlinked ancestor under BaseImages is refused with
  `lab.baseImagePath.reparsePoint`.
- Approved-root and bound-hash re-check at Create: `CreateAsyncLocked`
  re-runs `CheckBaseImageBounds(lab.BaseImagePath)` BEFORE preflight
  reads the file, so a path that moved outside the approved roots
  between Plan and Create fails before any preflight read leaks bytes
  from a retargeted file.
- Unbound legacy plans fail closed: a lab manifest without
  `BaseImageBoundHash` is refused with
  `lab.baseImage.boundHash.required` at CreateAsync with zero backend
  calls. The previous "we do not retro-fail them" branch is removed.

Three new tests added to `ResearchBaseImageBindingTests`
(`Plan_RejectsBaseImageUnderLinkedAncestorDirectory`,
`Create_RefusesUnboundPlan_WithZeroBackendCalls`,
`Create_RechecksApprovedRootAndRefuses_WhenBaseImageNoLongerUnderApprovedRoot`).

**R-09 ORACLE P0/P1/P2 corrections:**
- OutcomeUnknown reservation retained against cap: a process-local
  `pendingCheckpointReservations` dictionary keyed by owned folder
  accumulates one outstanding reservation per OutcomeUnknown
  submission whose checkpoint did not subsequently appear in
  `ListCheckpointsAsync`. The cap check compares
  `existing.Count + pendingReservations` against the cap, so a later
  caller cannot slip past while a prior create is in flight-unknown.
  Opportunistic on-entry reconcile decrements the shadow when
  observed entries exceed the reserved baseline.
- Destroy-first cross-operation linearisation: new
  `DestroyThenQueuedStart_StartWaitsForLease_ThenRejectsDestroyedState`
  exercises the spec's named guarantee with a deterministic ordering
  (Destroy-first makes the race non-flaky because Destroy accepts any
  non-Destroyed state).
- Cancellation and timeout assertions:
  `QueuedOperation_Cancellation_SurfacesOperationCanceled` and
  `QueuedOperation_Timeout_SurfacesLabLockTimeout` pin the separable
  surfaces for each waiter-side exit path.
- Recovery test tightened: `LabLock_NotLeaked_OnBackendFailure` now
  asserts the injected `InvalidOperationException` actually reached
  the test, guarding against silent swallowing.
- Diagnostic naming: `lab.checkpoint.limitReached` renamed to
  `lab.checkpoint.capReached` in source + four test assertions across
  three test files, matching the ticket's acceptance criterion
  verbatim.

Four new tests added to `ResearchLabTransactionTests`. Worklist and
documentation updated; no push, no fingerprint change, no contract
change. Current branch tip is still `700107f2` — corrections are in
the working tree and will be committed only after ORACLE re-verifies.

Final suite totals after corrections:
- Core: **2089 / 2059 / 0 / 30** (unchanged fail/skip; +7 new tests).
- MCP: **263 / 252 / 11 / 0** (same pre-existing 11).

## Finding → ticket map

| Claude ID | ORACLE verdict | Ticket | Notes |
|---|---|---|---|
| 1 | CONFIRMED | R-02 | Lexical + canonical containment at verifier entry parse. |
| 2 | **PARTIALLY CONFIRMED** | R-03 | Shared no-follow walker. Link-kind coverage portion only. |
| 3 | CONFIRMED | R-01 | Includes four run/evidence call sites + MCP recombine. |
| 4 | CONFIRMED | R-01 | Lab-ID instance of the same policy gap. |
| 5 | **PARTIALLY CONFIRMED** | R-05 | Verified: ownership/identity gaps. Investigation: Hyper-V propagation claims. |
| 6 | CONFIRMED | R-14 | Stable digest + cross-check. |
| 7 | **PARTIALLY CONFIRMED** | R-11 | Verified: store-level repeat overwrite. Investigation: MCP reach. |
| 8 | **PARTIALLY CONFIRMED** | R-03 | Traversal-order portion only. Hang and error-string unproven. |
| 9 | CONFIRMED | R-10 | Non-terminal retryable state. |
| 10 | **PARTIALLY CONFIRMED** | R-12 | Verified: no terminal state + completion on cancel. Lockout claim refuted. |
| 11 | CONFIRMED | R-09 | Per-lab transaction. |
| 12 | **PARTIALLY CONFIRMED** | R-13 | Verified: no post-restore reconciliation. Running-to-Off example overlooks Core restart. |
| 13 | CONFIRMED | R-08 | Per-run transaction. |
| 14 | CONFIRMED | R-07 | Both run and lab sinks. |
| 15 | **PARTIALLY CONFIRMED** | R-06 | Verified: consumer DI frozen. Unsupported MCP limit-setter claim not expanded. |
| NEW-001 | CONFIRMED | R-04 | Preflight gate on create. |

## Shared root-cause consolidations (per ORACLE §"Shared causes")

- **R-03** = findings **2 + 8** → one defect, two regression axes.
- **R-01** = findings **3 + 4** → one canonical identity primitive, two
  separate call-site families retained.
- **R-07** = finding **14** at both run and lab writers → one shared
  atomic-publish helper.

## Foundational tickets (others depend on them)

```
R-01 ─► R-02 ─► (verify path entries)
   ├──► R-03 ─► R-14
   ├──► R-04 ─► R-05
   ├──► R-07 ─► R-08 ─┐
   │        ├──► R-09 ─► R-10
   │        │       └──► R-13
   │        └──► R-11 ─► R-12
   └──► (all lab/run paths)

R-06 (PAUSED by user) ─► R-09, feeds R-04/R-05 effective policy

R-15 waits on R-01…R-14.
```

## Preserved security controls

None of these tickets relax an existing control. Specifically:

- Networked-mode refusal in `CreateAsync` is preserved and precedes
  the new preflight gate (R-04).
- Existing junction tests
  (`ResearchEvidenceReparsePointTests`) remain green; R-03 adds
  coverage on top (R-03 acceptance #1–#4 extend the surface, do not
  remove the existing writer-refuse + verifier-flag pair).
- ADR-0001's "evidence integrity only, no provenance" scope is not
  changed; R-11 and R-14 harden integrity, not provenance.
- All MCP tool shapes are preserved; no new tool added, no existing
  tool renamed or removed. R-01 only tightens argument validation.

## Investigations (not fixes) filed by partial-confirm tickets

- `.scratch/research-workbench/investigations/base-image-propagation.md`
  (R-05): Hyper-V VHDX parent lock behaviour.
- `.scratch/research-workbench/investigations/completion-save-reach.md`
  (R-11): survey of MCP paths that reach `IResearchCompletionStore.SaveAsync`.
- `.scratch/research-workbench/investigations/restore-outcomes.md`
  (R-13): full enumeration of Core restore outcomes and manifest
  mapping.

These investigations may raise severity of partially-confirmed
findings in follow-up tickets but **do not** gate the ticket they
attach to.

## Ticket index files

- `R-01-canonical-id-and-ownership.md`
- `R-02-manifest-entry-containment.md`
- `R-03-no-follow-bundle-inventory.md`
- `R-04-preflight-gate-on-create.md`
- `R-05-baseline-binding.md`
- `R-06-effective-settings-wiring.md`
- `R-07-atomic-manifest-write.md`
- `R-08-per-run-transaction.md`
- `R-09-per-lab-transaction-and-caps.md`
- `R-10-partial-teardown-retryable.md`
- `R-11-write-once-completion.md`
- `R-12-cancellation-terminal-state.md`
- `R-13-restore-state-reconciliation.md`
- `R-14-finalization-digest-consistency.md`
- `R-15-qualification-sprint.md`
- `R-16-dedicated-mcp-per-call-authorization.md` — promoted from
  PROPOSED to BACKLOG on 2026-12-30 by user decision; P1. Context is
  the ENOCH // ONE umbrella architecture approval; see
  `.scratch/enoch-migration/provider-interfaces.md` Seam 4.
- `R-20-concurrent-mutation-hardening.md` — filed 2026-12-31
  during R-03 reconciliation; P3. Tracks the concurrent-mutation
  class separately from R-03's static-link class so the latter
  can be qualified independently. Neither prototype walker is
  wired into production.

## R-03 / R-07 / R-08 REVIEW reconciliation

Per user decision 2026-12-30: "Reconcile R-03, R-07 and R-08
individually through documented acceptance criteria. Preserve their
REVIEW status until independently qualified." Reconciliation notes:

- `R-03-reconciliation.md` — tracks the `AttributesToSkip = 0` design
  choice vs the spec's literal `ReparsePoint` requirement.
- `R-07-reconciliation.md` — tracks the `OperationFailed` vs
  `TransientFailure` error-kind choice for atomic-manifest failures.
- `R-08-reconciliation.md` — tracks the `OperationFailed` vs
  `TransientFailure` error-kind choice for transaction timeout.

Each reconciliation note states the spec line verbatim, the current
implementation line + file, the design rationale, and the acceptance
criterion to pass before the ticket may exit REVIEW.

## Current tree state at planning time

- Branch: `feat/research-workbench`, tip `50aa3b7e` (preserved).
- Working-tree modifications: the diagnostic-label addition in
  `src/ExHyperV.Core/Infrastructure/Diagnostics/LogRecord.Labels.cs`
  (+2/−1), uncommitted.
- Untracked additions from planning: `review-claude.md`,
  `review-oracle.md`, this `remediation/` directory (16 files).

No remote GitHub issues created. Local planning only, as directed.

## Implementation log

### R-01 — status → REVIEW (independent verifier required)

**Convergence pass** (after comparing with ORACLE's parallel R-01 at
`C:/sandbox-tools/ExHyperV-Oracle` on branch `review/oracle`):

- **Tightened resolver** — regex is now strict lowercase
  `[a-z0-9][a-z0-9._-]{0,63}`. Previously accepted `[A-Za-z0-9]`,
  which on Windows's case-insensitive filesystem lets `abc` and
  `ABC` map to the same folder with two distinct "canonical" ids —
  an identity-binding break. Reserved Windows device names (CON,
  PRN, AUX, NUL, COM1..9, LPT1..9, with or without extension) are
  rejected on input.
- **Resource-identity binding** added to `ResearchLabService.GetAsync`.
  A loaded lab's `VmName` must equal `ExHyperV-Research-{canonicalId}`
  and its `DifferencingDiskPath` must equal
  `{OwnedFolder}/{DifferencingDiskFileName}`. Planted manifests that
  redirect a lab's Destroy/Start/Stop/Checkpoint operations to
  another lab's VM or disk return `lab.resource.identityMismatch`
  (surface `NotFound`).
- **`GetVmName(labId)` helper** centralises the VM-name convention
  so Plan, Create, Destroy, and the GetAsync resource check all
  agree on the same string.
- **Two tests from ORACLE pulled in**:
  - `Mcp.Tests/Hosting/TransportTests.RegisteredResearchToolsRejectNonCanonicalIds`
    — stdio-level integration: every registered Research tool must
    reject a non-canonical id before touching disk.
  - `Mcp.Tests/Research/ResearchLabToolsTests.Destroy_WithMismatchedResource_DoesNotReachBackend`
    (DataRows: `vmName`, `differencingDiskPath`) — confirms the
    resource-identity guard stops Destroy from reaching the backend
    with another lab's resources.
- **NOT pulled from ORACLE**:
  `ReparsePointSafety.EnsureNoReparseAncestors` call-site additions
  in `ResearchLabService.GetAsync` and `WriteAsync`. Those extend
  junction protection to new call sites and belong to **R-03**, not
  R-01. ORACLE's deeper lab-service surface (ReparsePointSafety
  wiring) and my converged surface are therefore intentionally
  different; the R-03 ticket will close that gap.

**Second convergence pass** (after ORACLE's follow-on R-01 additions):

- **Completion-record identity binding** —
  `ResearchCompletionStore.SaveAsync` refuses a payload whose
  `completion.RunId` disagrees with the resolver's canonical id
  (`completion.identity.mismatch` / `InvalidArgument`). `GetAsync`
  rejects a tampered `completion.json` whose embedded RunId drifted
  (`completion.identity.mismatch` / `NotFound`, enumeration-safe).
  Without this, run A's completion record could be written into run
  B's folder.
- **Defence-in-depth check in `ResearchEvidenceService.FinalizeAsync`**
  — after loading the completion via the store (which now binds
  identity), Finalize re-checks `completionLoad.Data.RunId == runId`
  before building the receipt.
- **New regression test**:
  `ResearchIdentityTests.CompletionStore_RejectsPayloadWhoseRunIdDiffersFromOwnedFolder`
  covers both SaveAsync's write-side guard and GetAsync's load-side
  guard, including a planted mismatched `completion.json`.
- **Fixture hardening** — the three manifest-planting tests
  (`RunService_RejectsIdentityMismatch_...`,
  `LabService_RejectsIdentityMismatch_...`,
  `CompletionStore_RejectsPayloadWhoseRunIdDiffersFromOwnedFolder`)
  now build their planted manifests via the production
  `JsonSerializer` + `{Run,Lab,Completion}JsonContext` (ORACLE's
  pattern) instead of hand-rolled JSON strings. The tests survive
  schema evolution of the Run / Lab / ResearchRunCompletion records
  without silent drift.

- **Pre-change baseline** (Research + Diagnostics subset): 170 total /
  163 passed / 0 failed / 7 skipped.
- **Red state confirmed** first: 14 compile errors naming
  `ResearchIdentity` / `ResolvedResearchPath`, plus 3 tests failed
  against the un-migrated callers.
- **Green state**: `ResearchIdentityTests` — 18 / 18 passed.
  Research + Diagnostics subset after migration — **188 total / 181
  passed / 0 failed / 7 skipped** (+18 passed, 0 new failures, 7
  pre-existing Hyper-V opt-in skips unchanged).
- **Full Core suite** after second convergence: **1923 total / 1893
  passed / 0 failed / 30 skipped** (pre-R-01 baseline 1904/1874/0/30
  → delta +19 passed, 0 new failures).
- **Full MCP suite** after convergence: **258 total / 247 passed / 11
  failed / 0 skipped**. Against the pre-T10d run of **252 / 241 / 11 / 0**
  this is **+6 total and +6 passed**. The three T10d evidence tests
  account for one increment of three. R-01 adds one stdio test that
  calls 17 registered routes and two lab resource mismatch data rows.
  The inferred intermediate count is 255 total and 244 passed.
  The reported feature subset passed **12 / 12**. The separate Oracle
  worktree passed **18 / 18** with the three Research test classes and
  the stdio regression. Keep those selections separate. Both full-suite
  endpoints report 11 failures. Case-by-case attribution remains part
  of qualification.
  [T10d evidence cases](../../../src/ExHyperV.Mcp.Tests/Research/ResearchEvidenceToolsTests.cs#L26) · [Registered route case](../../../src/ExHyperV.Mcp.Tests/Hosting/TransportTests.cs#L57) · [Lab data rows](../../../src/ExHyperV.Mcp.Tests/Research/ResearchLabToolsTests.cs#L48)
- **Diagnostic registration** preserved:
  `AllDiagnosticCallSitesResolveToRegisteredLabelsWithoutSilentOtherFallback`
  remains green after adding `ResearchIdentity`, `ResolveLab`,
  `ResolveRun` labels to `LogRecord.Labels.cs`.
- **`git diff --check`**: only LF/CRLF informational warnings; no
  whitespace errors.
- **Checkpoint**: `git rev-parse HEAD` =
  `50aa3b7eb14f1d43965857f1024ee73f2580875a` (preserved; no new
  commits).

### R-01 — affected files (actual)

Modified:
- `src/ExHyperV.Core/Infrastructure/Diagnostics/LogRecord.Labels.cs`
  (added `ResearchIdentity`, `ResolveLab`, `ResolveRun`).
- `src/ExHyperV.Core/Research/Labs/ResearchLabService.cs`
  (Plan + Create + Destroy + Get + Write funnel through
  `ResearchIdentity.ResolveLab`, loader asserts identity match,
  obsolete `GetWorkspaceFolder` / `GetManifestPath` helpers deleted).
- `src/ExHyperV.Core/Research/Runs/ResearchCompletionStore.cs`
  (both SaveAsync and GetAsync resolve through
  `ResearchIdentity.ResolveRun`; private `GetRunDirectory` removed).
- `src/ExHyperV.Core/Research/Runs/ResearchEvidenceService.cs`
  (FinalizeAsync + VerifyAsync resolve through
  `ResearchIdentity.ResolveRun`; private `ResolveBundleRoot` removed).
- `src/ExHyperV.Core/Research/Runs/ResearchRunService.cs`
  (PlanAsync validates and canonicalises the referenced `labId`,
  GetAsync resolves + identity-matches the loaded manifest,
  WriteAsync resolves the owned folder, obsolete `GetRunFolder` /
  `GetManifestPath` helpers deleted).
- `src/ExHyperV.Mcp/Tools/ResearchRunTools.cs`
  (Execute resolves through `ResearchIdentity.ResolveRun` and no
  longer recomputes `Path.Combine(settings.Paths.Evidence, runId)`).

Added:
- `src/ExHyperV.Core/Research/Abstractions/ResearchIdentity.cs` — the
  resolver + `ResolvedResearchPath` record + `IdentityMismatchError`
  helper.
- `src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchIdentityTests.cs`
  — 18 regression tests covering slices 1–6 (traversal, rooted /
  UNC / drive / ADS, canonical UUID v7, simple kebab-id
  backward-compat, run + lab identity-mismatch mapping to
  `NotFound`, every-service-forwards, legitimate round-trip).

### R-01 — preserved controls (verified)

- **Checkpoint `50aa3b7e`** — branch tip unchanged.
- **Diagnostic-label correction** — the earlier `+2/−1` addition is
  still present and the diagnostic registration test is green.
- **Networked-mode refusal** — unchanged in
  `ResearchLabService.CreateAsync`; the new resolver call is
  placed *after* the Planning-state gate and *inside* the Create
  flow, matching the existing control ordering.
- **Junction protections** — not touched in R-01. The existing
  `ResearchEvidenceReparsePointTests` continue to pass (2/2).
- **MCP authorization policies** — no change to ToolRegistry,
  Program.cs DI, access modes, or toolset membership. The MCP
  Research-tool test file (`ResearchRunToolsTests`,
  `ResearchLabToolsTests`, `ResearchEvidenceToolsTests`) is 15/15
  green.
- **ADR-0001 integrity-only semantics** — unchanged; the resolver
  is identity-and-containment, not provenance.

### R-01 — feature worktree follow-up

The feature implementation now uses the Oracle spelling and root handling
fixes, filters enumeration by successful canonical lookup, preserves the
Completion mismatch through the MCP finalizer, and checks lab resource
ownership through the bound Hyper-V GUID and disk file identity. The
ancestor check visits the workspace before its manifest or disk. A
recording probe covers invalid IDs and the stop at a rejected ancestor.
The registered stdio case exercises 18 ID-taking requests. Fresh review
also verified standard and extended UNC share handling, exact VM home
matching, and GUID-based unregistration before workspace cleanup.

| Suite | Total | Passed | Failed | Skipped |
|---|---:|---:|---:|---:|
| Targeted Core and diagnostic labels | 195 | 188 | 0 | 7 |
| Targeted MCP Research | 18 | 18 | 0 | 0 |
| Full Core | 1,936 | 1,906 | 0 | 30 |
| Archived checkpoint MCP | 255 | 244 | 11 | 0 |
| Full MCP | 258 | 247 | 11 | 0 |

The feature and archived checkpoint reports have the same 11 failing
test names and identical failure diagnostics. The checkpoint run
establishes the 255 total and 244 passed intermediate baseline before
R-01. The Core skips include seven opt-in Hyper-V cases. The exact feature
source inventory SHA-256 reviewed and qualified was
`e43f276a3e84fb90aa214ac5db2e5d8438b00b2107243faf233cc3cef4555f64`.

### R-02 verification

The 19 unsafe-entry cases all failed before containment was added. The
final focused Core evidence suite passed 53 of 53 and MCP evidence passed
4 of 4. Independent review checked validation before entry access,
canonical path reuse, and the registered MCP route. The sibling-prefix
fixture and cancellation checks were tightened after review.

### R-03 verification

The first no-follow regression run had 2 passes and 7 failures. The first
full Core run had 1,939 passes, 1 failure and 30 skips. The failure was
the diagnostic-label registration for the new bundle access error. After
registering the label and applying independent review feedback, the
full Core run had 1,941 passes, 0 failures and 30 skips out of 1,971.
The Windows junction and file-link controls passed. Seven opt-in live
Hyper-V cases remain among the skips.

The walker enumerates one directory level at a time, including link nodes
so it can diagnose them, and checks attributes before descending. The
writer and verifier regressions observe no hash opens for linked entries.

### R-04 verification

The missing-base-image case reproduced successful provisioning before
the gate. After the fix and the fresh-measurement review follow-up,
focused Core passed 73 of 73, and MCP Research passed 21 of 21.
Full Core passed 1,956 of 1,986 with 30 opt-in skips and zero failures.
Full MCP passed 250 of 261 with the same 11 failing test names as the
archived checkpoint and zero skips. Live Hyper-V qualification remains
outstanding. Fresh host facts expire at 30 seconds, measured from the
start of sampling. Older plans without a pinned disk requirement must
be planned again before provisioning.

### R-07 verification

Before the fix, all three interrupted-write regressions reproduced damaged
prior manifest bytes. After atomic publication, the first focused run had
65 passes and one mismatch in the locked-file diagnostic assertion.
Windows reported AccessDenied during replacement. After correcting the
assertion and adding the paused-writer reader control, all 67 focused
Core tests passed without skips. Independent review verified previous
bytes, cleanup, and public reader behavior. The full-suite result for
this cumulative worktree is tracked with the next qualification run.

### R-08 verification

Three overlap regressions demonstrated lost updates before the change.
After registering the timeout call site, all 32 focused Core cases
passed with zero skips. Independent review checked the process-local
canonical-directory key and lease lifetime. The 30-second default can
be set at service construction. Timeout uses the existing OperationFailed
kind with the run.transaction.timeout diagnostic. The running-step
overlap uses two step updates because warning acknowledgements and step
recording require distinct lifecycle states.

### R-11 verification

Three of four Completion tests failed before write-once publication.
The publication failure cleanup test passed before and after the fix.
The first green Core run passed 102 focused cases. After the independent
review follow-up, the transaction and finalization rerun passed 43 of 43.
The competing Save waits during Finalize, and finalization removes
orphaned staging before producing the checksum inventory.

### R-12 verification

Before the fix, three cancellation-after-start cases left the run Running.
The pre-start control passed. The first focused Core run passed 61 cases.
After independent review and regressions for cancellation during
non-cooperative cleanup and a separate Cancel request, 63 focused cases
passed with zero failures or skips. The default recovery cleanup budget is
30 seconds. It bounds the wait and records a timeout when an adapter
continues past the deadline.

### R-14 verification

Four initial digest cases failed before the fix. The final focused Core
evidence, Completion and diagnostics run passed 76 of 76. Independent
review verified digest reuse, rechecks before the commit marker, and
required checksum coverage for a present inner manifest. Raw checksum-only
fixtures without an inner manifest continue to verify.

The latest full-suite runs were at R-04. Full Core had 1,956 passes and
30 skips out of 1,986. Full MCP had 250 passes and 11 failures out of 261,
with the same failure names as the archived checkpoint. The cumulative
R-14 tree received focused runs. Final cumulative full-suite and live
Hyper-V qualification remain outstanding.
