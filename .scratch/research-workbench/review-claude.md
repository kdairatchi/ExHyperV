# Independent code-review report — `feat/research-workbench`

Source: `/code-review` run on 2026-12-30 against ExHyperV, base
`7bdf123c` → head `50aa3b7e`, acting as **ENOCH's independent architecture
and security reviewer**. Delivered to this session as the `code-review`
subagent's final hand-back. This file reproduces the report verbatim —
original finding IDs (array index), severity, file references, technical
evidence, affected invariants, reachability analysis, recommended
corrections, verification requirements, and per-subsystem verdicts. No
findings were omitted or reinterpreted. Production code was not modified
while exporting.

---

## Review approach (as reported by the reviewer)

- Phase 0: diff resolved via `git diff 7bdf123c..50aa3b7e` (`git show
  50aa3b7e:<path>` for file content).
- Phase 1: four parallel forks, each capped at 8 candidate findings on
  its subsystem.
- Phase 2: deduped the runId-into-`Path.Combine` class (four callsites:
  `ResearchRunService`, `ResearchEvidenceService`,
  `ResearchCompletionStore`, `ResearchRunTools.Execute`) and the
  non-atomic `File.Create` `WriteAsync` class
  (`ResearchRunService` + `ResearchLabService`) into merged findings.
- Phase 3: sweep for gaps; kept lab-specific `labId` variant separate
  because the fix lives in a different class.
- All candidates classified against both axes
  (engineering + specification/security). All CONFIRMED by direct file
  read of the head commit; no HYPOTHESIS, no fabricated attack paths.

Severity distribution: **8 important/security**,
**7 important/correctness**, **0 nits retained after cap**.

Dropped from the final list (rank 16+, would re-surface in a follow-up
pass):

- `ResearchEvidenceBundleWriter.cs:60` — prior-attempt `File.Move`
  without `overwrite`.
- `ResearchEvidenceBundleWriter.cs:213` — `manifest.sha256` CRLF /
  `ReadOnly` attrs.
- `ProfileResolver.cs:124` — mutates raw `JsonObject` from store.
- `ResearchAdapterRunner.cs:30` — `executionClaims` `SemaphoreSlim` leak.
- `ResearchAdapterRunner.cs:205` — non-deterministic adapter fan-out.
- `HashMetadataAdapter.cs:100` — TOCTOU on `MaxAdapterInputBytes`.
- `ResearchSettingsLoader.cs:90` — missing `schemaVersion` silently
  accepted.
- `ResearchSettingsService.cs:155` — swallowed `JsonException` destroys
  existing overrides.
- `ResearchSettingsService.cs:75` — `SetAllowedValuesAsync` accepts
  empty/dup values.
- `ResearchSettingsService.cs:194` — `.pending` sidecar overlay race.
- `ResearchLabService.cs:235` — destroy workspace delete/recreate loses
  manifest on failure.

---

## Per-subsystem verdict

| Subsystem | Verdict |
|---|---|
| Evidence integrity (`ResearchEvidenceVerifier` / `BundleWriter` / `CompletionStore` / `EvidenceService`) | **FAIL** |
| Research runs (`ResearchRunService` / `ResearchAdapterRunner`) | **FAIL** |
| Research labs (`ResearchLabService` / `DefaultLabHyperVBackend`) | **FAIL** |
| Settings / overlay plumbing (`ResearchSettingsService` + `Program.cs` DI) | **FAIL** |
| Preflight | **NOT TESTED** standalone |
| MCP tool surface (`ResearchEvidenceTools` / `ResearchLabTools` / `ResearchProfileTools` / `ResearchRunTools` / `ResearchSettingsTools` / `Program.cs`) | **FAIL** |
| Profile loader / resolver / validator / canonical JSON | **PASS with follow-up** |
| Adapters (`HashMetadataAdapter` / `ToolAdapterRegistry` / `NoopAdapter` / contracts) | **PASS with one left-out nit** |
| Repository conventions | **PASS** |

**Overall verdict for the branch against both axes: FAIL. Do not merge
until at minimum findings 1–8 (all security-category) are fixed and
regression tests land.**

### Subsystem notes (verbatim from the reviewer)

- **Evidence integrity — FAIL.** Verifier accepts manifest entries that
  traverse outside the bundle (hash-equality oracle on arbitrary host
  files); writer's reparse-point scan is scoped to `artifacts/` only and
  the complementary verifier check only inspects directories; double-hash
  races between `evidence-manifest.json` and `manifest.sha256`;
  `CompletionStore` silently overwrites `completion.json`;
  `EnumerateFiles` follows reparse cycles. ADR-0001 scopes this
  subsystem to "evidence integrity only" — these findings directly
  violate that invariant.
- **Research runs — FAIL.** `runId` not validated before `Path.Combine`
  at every entry; `TransformAsync` has no per-`runId` lock; `WriteAsync`
  non-atomic `File.Create` truncates on any mid-write failure;
  cancellation inside the step loop leaves `Run.State=Running` forever
  with no completion row and refuses retry via terminal-state guard.
- **Research labs — FAIL.** `labId` not validated → `Directory.Delete`
  recursive outside the Workspaces root; `baseImagePath` accepted raw →
  cross-lab VHDX chaining; `DestroyAsync` unconditionally terminal on
  backend partial failure → orphan VM; `RestoreCheckpointAsync` doesn't
  resync `Lab.State` to post-restore power state → stuck lab; TOCTOU on
  `MaxCheckpointsPerLab` and other state transitions; `WriteAsync`
  shares the non-atomic `File.Create` pattern.
- **Settings / overlay plumbing — FAIL.** `ResearchSettings` is
  registered as singleton=`Default`; overlay writes via MCP never
  propagate to the long-lived `RunService` / `LabService` /
  `EvidenceService` — safety overrides and limit updates silently
  ignored until process restart. Also `.pending` sidecar race and
  swallowed-`JsonException` overwrite (both left out of the 15-cap but
  recommended for follow-up).
- **Preflight — NOT TESTED in isolation.** Reviewed only incidentally
  through the settings fork; no standalone finding confirmed.
  `ResearchPreflightService` / `HostCapabilities` deserve a dedicated
  pass before merge (fail-closed path on check error,
  `HostCapabilities` cache poisoning).
- **MCP tool surface — FAIL.** Every finding tagged `security` in the
  list below is reachable via the MCP tool surface because `run_id` /
  `lab_id` are forwarded verbatim; also the singleton snapshot bug
  above.
- **Profile loader / resolver / validator / canonical JSON — PASS with
  follow-up.** One nit (`ProfileResolver.ComposeAsync` mutates raw
  `JsonObject` from `IResearchProfileStore` — only safe because
  `ProfileLoader` currently builds a fresh `JsonNode` per call; breaks
  the moment any overlay/caching store is introduced) left out of the
  cap. Verify with a regression test that calls `Resolve` twice against
  a store returning a shared `JsonObject`.
- **Adapters — PASS** with one left-out nit (`HashMetadata`
  `MaxAdapterInputBytes` TOCTOU — snapshot length then stream to EOF, no
  running-byte cap).
- **Repository conventions — PASS.** AGENTS.md gates
  (`Generator --check`, `sync-exhyperv-wow.mjs --check`, resx symmetry)
  are not exercised by this diff; `LogRecord.Labels.cs` is the only
  non-Research file touched, reviewed in the settings fork with no
  finding.

---

## Verification requirements for the top findings

Reproduced verbatim from the reviewer's summary — these describe the
regression tests expected before merge for the correspondingly-numbered
findings in the JSON block below.

- **`runId` / `labId` path-traversal (findings 3 and 4):** regression
  test that feeds `'..\\..\\x'`, `'C:\\attacker\\run'`, and a
  UUID-shaped-but-wrong-casing id to each MCP tool and asserts
  `InvalidArgument` before any filesystem touch.
- **Verifier manifest traversal (finding 1):** fuzz test that composes a
  `manifest.sha256` with `../`, absolute, and UNC-prefixed entries and
  asserts `VerifyAsync` returns a Fail without opening the external
  path.
- **Reparse-point scan (finding 2):** tests dropping both a reparse-point
  FILE at `<bundle>/completion.json` and under `logs/`, and a
  reparse-point DIR under `artifacts/`, asserting `FinalizeAsync` fails
  fast and `VerifyAsync` flags the file-level reparse point.
- **Double-hash race (finding 6):** test that mutates an artifact between
  the two hashing passes and asserts the committed
  `evidence-manifest.json` `Sha256` matches the `manifest.sha256` row
  (requires the suggested cross-check).
- **`CompletionStore` idempotency (finding 7):** test that calls
  `SaveAsync` twice with different payloads and asserts the second call
  returns an `AlreadyFinalized` / Conflict error.
- **Reparse cycle (finding 8):** integration test with a self-loop
  junction under `artifacts/` asserting `FinalizeAsync` returns a
  dedicated `bundle.writer.reparseCycle` error and does not hang.
- **Destroy idempotency (finding 9):** inject an `ILabHyperVBackend`
  that returns `deleteFailed`; assert the manifest stays in a retryable
  state and a second `DestroyAsync` re-invokes the backend.
- **Adapter cancellation (finding 10):** cancel the token mid-step;
  assert `Run.State` transitions to `Cancelled`, a completion row is
  written, and re-execute is rejected with
  `adapter.runner.start.alreadyTerminal` referencing `Cancelled` (not
  stuck Running).
- **Checkpoint cap TOCTOU (finding 11):** N parallel `CreateCheckpoint`
  calls at `count=cap−1`; assert exactly one succeeds.
- **Restore power-state sync (finding 12):** mock backend that reports
  Off after restoring a Running manifest; assert `Lab.State` is
  reconciled before the call returns.
- **`TransformAsync` race (finding 13):** two parallel
  `AddConfirmationAsync` calls; assert both confirmations persist.
- **Non-atomic `WriteAsync` (finding 14):** abort the serializer
  mid-write via a token tripped by a custom `JsonConverter`; assert the
  prior manifest is intact.
- **Singleton `ResearchSettings` reload (finding 15):** call
  `research_settings_set_safety_override` to downgrade a code, then
  invoke a run that would trip the overridden code; assert the override
  takes effect without a process restart.

---

## Findings

The reviewer's output contract was the JSON block below. Finding IDs are
the array index (1-based). All 15 are retained; none dropped or
reinterpreted. Every finding is **CONFIRMED** per the reviewer's
own classification (direct file read of head commit; no HYPOTHESIS, no
PRE-EXISTING, no NOT APPLICABLE).

```json
[
  {
    "file": "src/ExHyperV.Core/Research/Runs/ResearchEvidenceVerifier.cs",
    "line": 109,
    "summary": "VerifyAsync parses relative paths out of manifest.sha256 and feeds them into Path.Combine(bundleRoot, rel) with no check that the resolved path stays inside bundleRoot. A manifest whose entries contain forward-slash '..' segments (or absolute/UNC paths) causes the verifier to hash arbitrary host files and attest their integrity. Breaks the central evidence-integrity invariant that the verifier only speaks for files inside the bundle. Fix: for every entry call Path.GetFullPath, reject rooted/UNC/drive-letter forms, and refuse any entry whose canonical path is not a descendant of the canonical bundleRoot before any hash call.",
    "failure_scenario": "A bundle built or tampered with by an attacker ships a manifest.sha256 row '<hash>  ../../../Users/<user>/.ssh/id_rsa'. Verifier opens and SHA-256s id_rsa; if the attacker already knows (or guesses) the hash, VerifyAsync returns Verified=true and the bundle is accepted — a hash-equality oracle plus an attestation on files outside the bundle.",
    "severity": "important",
    "category": "security"
  },
  {
    "file": "src/ExHyperV.Core/Research/Runs/ResearchEvidenceBundleWriter.cs",
    "line": 69,
    "summary": "The reparse-point scan only walks bundleRoot/artifacts/, so completion.json, redaction.json and any other adapter-dropped file at the bundle root or under logs/ can be a symlink/junction and still commit; the verifier's complementary check only flags reparse-point DIRECTORIES, not files, so a reparse-point FILE placed anywhere in the bundle passes both passes while its hash is computed over external content. Fix: in the writer, enumerate the whole bundleRoot (files and directories) for FileAttributes.ReparsePoint; in ResearchEvidenceVerifier, extend the reparse check to files as well as directories.",
    "failure_scenario": "Attacker with write access to the bundle dir replaces completion.json with a symlink to attacker.json. Writer scans only artifacts/ — misses it; hashes bytes from attacker.json into both manifests. Verifier only checks dirs — also misses it. The authoritative completion the bundle commits is sourced from outside the bundle without any integrity flag.",
    "severity": "important",
    "category": "security"
  },
  {
    "file": "src/ExHyperV.Core/Research/Runs/ResearchRunService.cs",
    "line": 271,
    "summary": "GetRunFolder / GetManifestPath concatenate caller-supplied runId into settings.Paths.Evidence via Path.Combine with no format check beyond IsNullOrWhiteSpace. The MCP tools research_run_get/start/cancel/ack_* forward runId verbatim, ResearchEvidenceService.ResolveBundleRoot (line 128), ResearchCompletionStore.GetRunDirectory and ResearchRunTools.Execute (line 92, which independently recomputes bundleRoot) share the identical bug. Path.Combine on Windows drops the root when a second absolute path is passed, and '..' segments traverse normally, so an attacker-chosen runId reads/writes arbitrary host locations. Fix: validate runId with a strict allowlist (GUID v7 D-form, or '^[a-zA-Z0-9][a-zA-Z0-9._-]*$' with no path separators / '..'), call Path.GetFullPath, and assert the result is a descendant of settings.Paths.Evidence at every entry point; derive bundleRoot server-side from the loaded manifest rather than re-combining the raw id.",
    "failure_scenario": "MCP client calls research_run_cancel with runId='..\\\\..\\\\AnotherApp\\\\run' (or a planted path containing run.json). GetAsync parses that manifest, TransformAsync rewrites it to Cancelled and WriteAsync lands outside the Evidence root; or research_evidence_finalize { runId:'..\\\\..\\\\WindowsBackup' } writes manifest.sha256/evidence-manifest.json into an unrelated directory.",
    "severity": "important",
    "category": "security"
  },
  {
    "file": "src/ExHyperV.Core/Research/Labs/ResearchLabService.cs",
    "line": 402,
    "summary": "GetWorkspaceFolder/GetManifestPath concatenate caller-supplied labId into the Workspaces root with no format check, and research_lab_destroy forwards labId verbatim. DestroyAsync then calls Directory.Delete(workspace, recursive: true). Combined with Path.Combine's absolute-override and '..' traversal, a labId pointing at any readable directory where a lab.json exists (or can be staged) triggers recursive deletion outside the Workspaces root. Fix: validate labId against a strict UUID regex at every service entry (Get/Destroy/Start/Stop/Create/Checkpoint*), reject non-canonical forms, and anchor-resolve the workspace path against the Workspaces root before any filesystem call.",
    "failure_scenario": "Caller invokes research_lab_destroy with labId='..\\\\..\\\\Documents\\\\project' where a lab.json has been written (drag-and-drop, planted manifest, or just an evidence sibling). GetAsync finds the manifest; DestroyAsync recursively deletes the Documents\\project tree.",
    "severity": "important",
    "category": "security"
  },
  {
    "file": "src/ExHyperV.Core/Research/Labs/ResearchLabService.cs",
    "line": 44,
    "summary": "PlanAsync accepts baseImagePath as any non-empty string and persists it raw into the manifest — no Path.GetFullPath, no reparse-point reject, no '.vhdx' extension check, no bounds check against a trusted base-image root. DefaultLabHyperVBackend.CreateDifferencingDiskAsync will happily parent a differencing VHDX at that path, including another lab's VHDX, creating an unintended cross-lab disk chain. Fix: canonicalise, reject reparse points, require '.vhdx', enforce file existence, and require the base image to live under a configured Paths.BaseImages root.",
    "failure_scenario": "Researcher plans Lab B with baseImagePath pointing at Lab A's lab.vhdx differencing disk; Lab B is created and Hyper-V writes propagate through the chain. Destroying Lab A deletes A's VHDX, silently corrupting B's disk chain and forfeiting any evidence captured in B.",
    "severity": "important",
    "category": "security"
  },
  {
    "file": "src/ExHyperV.Core/Research/Runs/ResearchEvidenceBundleWriter.cs",
    "line": 141,
    "summary": "Each artifact is hashed twice without a shared handle — BuildEvidenceManifestAsync records sha256 into evidence-manifest.json, then WriteManifestSha256Async re-hashes the same path seconds later for manifest.sha256. VerifyAsync only cross-checks manifest.sha256, so an artifact mutated (by the adapter, another process, or an attacker) between the two passes yields silently inconsistent inner/outer records and verify still returns true. Fix: hash each file exactly once, use that hash in both outputs, and have the verifier cross-check every evidence-manifest.json Sha256 against the matching manifest.sha256 row for the same relative path.",
    "failure_scenario": "Writer records sha(A) into evidence-manifest.json at t0; the artifact is rewritten to B at t1 (adapter finally path, racing writer, or attacker); writer records sha(B) into manifest.sha256. Verifier confirms both files hash to their manifest.sha256 values, reports Verified=true, but the committed inventory claims a hash the bundle no longer contains.",
    "severity": "important",
    "category": "security"
  },
  {
    "file": "src/ExHyperV.Core/Research/Runs/ResearchCompletionStore.cs",
    "line": 44,
    "summary": "SaveAsync silently overwrites an existing completion.json for the same runId — it deletes finalPath if present and moves the .writing into place with no idempotency guard and no 'already finalized' check parallel to the bundle writer's manifest.sha256 commit. A second SaveAsync can replace the authoritative completion after the runner wrote it but before FinalizeAsync reads it, and that replaced completion is what the evidence bundle commits. ADR-0001 scopes this subsystem to 'evidence integrity only' — silent overwrite directly violates that invariant. Fix: refuse SaveAsync when finalPath exists (or when manifest.sha256 commit marker exists), and require callers to opt into explicit replacement.",
    "failure_scenario": "Runner saves completion C1 at t0; a buggy retry or hostile caller invokes SaveAsync with C2 (fewer failures, different AdapterRecords) at t1; operator triggers Finalize at t2 and the bundle commits C2 as authoritative even though the actual run produced C1.",
    "severity": "important",
    "category": "security"
  },
  {
    "file": "src/ExHyperV.Core/Research/Runs/ResearchEvidenceBundleWriter.cs",
    "line": 225,
    "summary": "EnumeratePathsUnder, BuildEvidenceManifestAsync and WriteManifestSha256Async all call Directory.EnumerateFiles / EnumerateDirectories with plain SearchOption.AllDirectories — .NET follows junctions/symlinks by default, so a reparse cycle under bundleRoot recurses unboundedly before the attribute check sees the offending entry, and a one-level junction into a large tree (e.g. C:\\Windows) causes the writer to hash gigabytes of unrelated content into the manifest before refusing (if under artifacts/) or committing it. Fix: use the EnumerationOptions overload with AttributesToSkip = ReparsePoint and RecurseSubdirectories = true; bail out before descending if any top-level entry carries ReparsePoint.",
    "failure_scenario": "Attacker with write access to artifacts/ creates 'artifacts/a' → 'artifacts' self-loop. EnumeratePathsUnder recurses until a path-length exception; finalize dies with a generic 'finalize.failed' with no reparse-cycle hint, and the half-constructed bundle remains on disk.",
    "severity": "important",
    "category": "security"
  },
  {
    "file": "src/ExHyperV.Core/Research/Labs/ResearchLabService.cs",
    "line": 207,
    "summary": "DestroyAsync unconditionally transitions the manifest to LabState.Destroyed even when the backend reports a VM-destroy or disk-delete failure (failure is recorded only in StateReason). A later retry short-circuits at the 'already destroyed' guard, so a researcher who sees a partial failure can never retry — the real Hyper-V VM / VHDX lives on forever. Fix: on partial-cleanup failure stay in a retryable non-terminal state (e.g. DestroyFailed) that re-enters full destroy logic, and don't short-circuit when StateReason records a partial-cleanup failure. DefaultLabHyperVBackend.DestroyVmAsync (line 90) feeds this by collapsing every non-Unregistered result into one generic 'deleteFailed' kind — split retryable (Registered/InvalidState) from terminal (OperationFailed).",
    "failure_scenario": "DestroyVmAsync returns an error (RPC timeout / replication lock) while DeleteDiskAsync succeeds → manifest = Destroyed, VM still registered in Hyper-V. Re-calling destroy short-circuits with Ok and never touches Hyper-V again → orphan VM leaks resources and continues to appear in the host's VM list.",
    "severity": "important",
    "category": "correctness"
  },
  {
    "file": "src/ExHyperV.Core/Research/Runs/ResearchAdapterRunner.cs",
    "line": 171,
    "summary": "Cancellation inside ExecuteCoreAsync's step loop throws OperationCanceledException past both the Complete and Error branches, so the run is left in RunState.Running with no FinishedAtUtc and no completionStore row. The runner's subsequent 'terminal state' guard also refuses re-execute, so the run is orphaned permanently. Fix: wrap the step loop in try/catch(OperationCanceledException) → call runService.CancelAsync(runId, reason:'cancelled') and persist a Cancelled completion before rethrowing; also call per-adapter CleanupAsync in that catch so no half-state leaks.",
    "failure_scenario": "MCP host cancels CancellationToken while a long adapter runs → Run.State stays Running forever. Retries hit 'adapter.runner.start.terminalState' (and Planned-only check refuses too), bundle finalize never runs, the run is unrecoverable through the API.",
    "severity": "important",
    "category": "correctness"
  },
  {
    "file": "src/ExHyperV.Core/Research/Labs/ResearchLabService.cs",
    "line": 283,
    "summary": "CreateCheckpointAsync enforces MaxCheckpointsPerLab with list-then-create and no lock, so two concurrent MCP callers both see count<cap and both proceed, exceeding LimitPolicy; the nameConflict check also races, producing duplicate-named checkpoints. The same read-then-write-State shape in CreateAsync / StartAsync / StopAsync / DestroyAsync lets state transitions interleave (Start+Destroy, two Starts, etc.). Fix: take a per-labId SemaphoreSlim around every mutating transition (parallel to ResearchAdapterRunner's executionClaims), or re-read + reject on post-condition drift.",
    "failure_scenario": "cap=5, lab has 4 checkpoints, two research_lab_checkpoint_create calls arrive back-to-back → both see 4<5, both call the backend → the lab holds 6 checkpoints, breaching LimitPolicy and potentially tripping Hyper-V storage limits.",
    "severity": "important",
    "category": "correctness"
  },
  {
    "file": "src/ExHyperV.Core/Research/Labs/ResearchLabService.cs",
    "line": 338,
    "summary": "RestoreCheckpointAsync commits the restore via the backend but doesn't resync Lab.State to the VM's post-restore power state (Standard snapshots carry captured power state; Production snapshots leave the VM Off). The manifest-vs-reality drift then breaks later gates — StartAsync refuses because manifest still says Running, StopAsync calls backend on an already-off VM, etc. Fix: after a successful restore, query the backend for current power state and sync Lab.State, or transition to Stopped and require an explicit StartAsync.",
    "failure_scenario": "Lab is Running; researcher restores a Standard checkpoint taken while the VM was Off → backend turns VM off, manifest still says Running → StartAsync returns 'lab.start.wrongState' (State != Provisioned|Stopped), lab becomes unstartable without a manual manifest edit.",
    "severity": "important",
    "category": "correctness"
  },
  {
    "file": "src/ExHyperV.Core/Research/Runs/ResearchRunService.cs",
    "line": 245,
    "summary": "TransformAsync is read-modify-write with no per-runId lock, and runs for a single runId can be reached concurrently (e.g. two MCP calls AddConfirmationAsync / AcknowledgeWarningAsync / StartAsync, or StartAsync overlapping RecordStepAsync). Both callers load the same stale manifest, both transform, the second WriteAsync wins and silently drops the first caller's confirmation/warning ack or clobbers a Planned→Running transition. Fix: guard GetAsync+transform+WriteAsync with a per-runId SemaphoreSlim (same pattern as ResearchAdapterRunner.executionClaims).",
    "failure_scenario": "Two near-simultaneous research_run_add_confirmation acks for the same runId → only the second RunConfirmation persists; a required-confirmation gate can be partially bypassed when the race overlaps a Planned→Running start.",
    "severity": "important",
    "category": "correctness"
  },
  {
    "file": "src/ExHyperV.Core/Research/Runs/ResearchRunService.cs",
    "line": 260,
    "summary": "Both ResearchRunService.WriteAsync (line 260) and ResearchLabService.WriteAsync (line 374) serialize JSON directly over File.Create(manifestPath), which truncates the existing file in place. Any mid-write failure — OperationCanceledException from the passed token, JsonException, UnauthorizedAccessException from AV, disk full, process kill — leaves run.json / lab.json truncated, and GetAsync then returns '*.manifest.malformed' for the rest of time: the run/lab is unreadable and therefore unresumable / undeletable through the API. Fix: serialize to a '<id>/run.json.tmp' (lab.json.tmp) sibling and File.Move(..., overwrite:true) for atomic replace; also catch OperationCanceledException so the prior manifest survives.",
    "failure_scenario": "CreateAsync succeeds through VM creation and calls WriteAsync for the Provisioned manifest; caller cancels the CancellationToken mid-SerializeAsync. File.Create already truncated the Planning manifest to 0 bytes → next GetAsync returns malformed. The real Hyper-V VM exists but the lab can't be managed or destroyed through the service without a manual manifest repair.",
    "severity": "important",
    "category": "correctness"
  },
  {
    "file": "src/ExHyperV.Mcp/Program.cs",
    "line": 258,
    "summary": "ConfigureServices registers ResearchSettings as Singleton = ResearchSettings.Default; ResearchRunService / ResearchCompletionStore / ResearchEvidenceService / ResearchLabService are constructed once from that snapshot. Overlay writes via research_settings_set_* update the on-disk JSON but the long-lived services keep their initial snapshot — MaxCheckpointsPerLab, MaxAdapterInputBytes, safety severities and Paths.* are effectively frozen for process lifetime. Fix: reload the composite ResearchSettings on each tool call (inject IResearchSettingsService and have consumers read .LoadAsync result per request), or wire an in-process watcher that refreshes the singleton after every successful overlay write, so safety downgrades/upgrades actually take effect without a process restart.",
    "failure_scenario": "Researcher raises LimitPolicy.MaxCheckpointsPerLab from 8 to 32 via MCP (succeeds); CreateCheckpoint still refuses at the ninth. Same shape for safety overrides — profile validation keeps rejecting what the researcher thinks they just downgraded, and an operator genuinely removing an override does not re-enable the gate until the next process start.",
    "severity": "important",
    "category": "correctness"
  }
]
```

---

## Classification key (as applied by the reviewer)

- **CONFIRMED** — defect verified by direct file read of head commit
  (`50aa3b7e`). All 15 findings above are CONFIRMED.
- **HYPOTHESIS** — reasoned but not verified at source. None in this
  report.
- **PRE-EXISTING** — defect inherited from before the base (`7bdf123c`).
  None in this report.
- **NOT APPLICABLE** — flagged by a reviewer step but ruled out before
  surfacing. None in this report.

---

## Scope note

- The diagnostic-label fix on this working tree
  (`LogRecord.Labels.cs` +2/−1) is **not in scope** of any of the 15
  findings. The reviewer placed it under "Repository conventions —
  PASS" with no finding.
- Checkpoint `50aa3b7e` is preserved as the research checkpoint; this
  export was written without modifying production code and without
  committing.
