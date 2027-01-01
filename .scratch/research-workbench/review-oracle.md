# ORACLE independent verification

**Qualification remains open.** The review covers all 15 exported findings and NEW-001. Nine are confirmed, and seven are partially confirmed. Findings 2 and 8 describe one missing filesystem control and need one fix with separate coverage for link types and traversal order.

## Scope and evidence

- Reviewed `feat/research-workbench` at `50aa3b7eb14f1d43965857f1024ee73f2580875a` against parent `7bdf123c`. The run, lab, evidence, settings, and preflight paths under review were introduced by the checkpoint. The unstaged diagnostic-label fix adds two labels and leaves these paths outside its diff. [Original review][claude] · [Diagnostic labels][labels]
- Read each candidate's source and callers, compared the feature paths with `git ls-tree` and `git diff --name-status`, inspected registry and policy code using `rg` and `Get-Content`, and read selected saved test outcomes with `Select-String`. `Get-FileHash` was used to check preservation of the exported review and the label fix. The verdicts are static. The saved regression and Windows results are historical evidence for the cases named below. This verification ran no builds, suites, live MCP operations, or Hyper-V operations. The latest full Core count of 1,904 total, 1,874 passed, 0 failed, and 30 skipped is the supplied baseline. The handoff records 11 failures in its last full MCP run. Current MCP counts remain pending qualification. [Saved Core results][core-trx] · [Saved Windows results][win-trx] · [MCP handoff][handoff-tests]
- The registered `research` toolset is selected by the launch preset, access mode, and optional tool list. `Get` and `Verify` are available in read mode when selected. Research mutations require a launch that permits management calls. Stdio relies on local process access. HTTP adds its host and origin checks and requires a bearer token for non-loopback access. The named research handlers use Core services without the object-level VM and file guards present in the corresponding standard tools. The generic Core API has a separate classification policy based on its bundled contract. The contract at this checkpoint contains no Research types. [MCP selection][registry] · [Call dispatch][dispatch] · [Transport access][http] · [Core API policy][api-policy] · [Bundled contract][api-contract]
- Evidence and workspaces default to the host user's local application data. Provisioning and filesystem effects also depend on the host process's permissions and underlying Windows or Hyper-V checks. Where a claim requires a writable bundle, a compatible manifest, a second process, or a particular backend result, that condition is recorded with the finding. [Research paths][paths] · [Evidence requirements][issue09]

**Verdict** concerns the submitted claim. **Confidence** reflects the evidence for the stated scope. **Severity** reflects potential impact under the stated prerequisites. **Priority** reflects remediation order. P0 is a release gate at an exposed boundary. P1 is required for qualification after its prerequisites. P2 follows the lifecycle controls it depends on. Each partial verdict retains a reportable defect of the narrower scope described below.

## Review reconciliation

Claude rated all 15 exported rows important and confirmed. The seed locations below preserve Claude's anchors. The finding sections identify the current control and sink locations.

| ID | Claude seed | Category | Claude | ORACLE | Confidence | Severity | Priority |
|---|---|---|---|---|---|---|---|
| 1 | ResearchEvidenceVerifier.cs:109 | Security | CONFIRMED | CONFIRMED | High | High | P0 |
| 2 | ResearchEvidenceBundleWriter.cs:69 | Security | CONFIRMED | PARTIALLY CONFIRMED | High | Medium | P0 |
| 3 | ResearchRunService.cs:271 | Security | CONFIRMED | CONFIRMED | High | High | P0 |
| 4 | ResearchLabService.cs:402 | Security | CONFIRMED | CONFIRMED | High | High | P0 |
| 5 | ResearchLabService.cs:44 | Security | CONFIRMED | PARTIALLY CONFIRMED | Medium | Medium | P1 |
| 6 | ResearchEvidenceBundleWriter.cs:141 | Security | CONFIRMED | CONFIRMED | High | Medium | P1 |
| 7 | ResearchCompletionStore.cs:44 | Security | CONFIRMED | PARTIALLY CONFIRMED | High | Medium | P1 |
| 8 | ResearchEvidenceBundleWriter.cs:225 | Security | CONFIRMED | PARTIALLY CONFIRMED | High | Medium | P0 |
| 9 | ResearchLabService.cs:207 | Correctness | CONFIRMED | CONFIRMED | High | High | P1 |
| 10 | ResearchAdapterRunner.cs:171 | Correctness | CONFIRMED | PARTIALLY CONFIRMED | High | Medium | P1 |
| 11 | ResearchLabService.cs:283 | Correctness | CONFIRMED | CONFIRMED | High | Medium | P1 |
| 12 | ResearchLabService.cs:338 | Correctness | CONFIRMED | PARTIALLY CONFIRMED | Medium | Medium | P2 |
| 13 | ResearchRunService.cs:245 | Correctness | CONFIRMED | CONFIRMED | High | Medium | P1 |
| 14 | ResearchRunService.cs:260 | Correctness | CONFIRMED | CONFIRMED | High | High | P1 |
| 15 | Program.cs:258 | Correctness | CONFIRMED | PARTIALLY CONFIRMED | High | Medium | P1 |
| NEW-001 | ResearchLabTools.cs:46 | Security and correctness | New | CONFIRMED | High | Medium | P0 |

## Security findings

### 1. Manifest entries escape the evidence bundle

- **Verdict, confidence, severity, priority.** CONFIRMED · High confidence · High severity · P0. The path from manifest text to a file open and returned checksum is direct.
- **Invariant and evidence.** Each checksum entry must identify a file inside the selected bundle. The reader validates row syntax and hash text, combines the unvalidated entry name with the bundle path, and opens the resulting path. It puts the computed value in the file check on both match and mismatch. [Evidence requirements][issue09] · [Verifier][verifier-entry] · [Hash open][verifier-open]
- **Reachability and impact.** A selected `research_evidence_verify` call reaches this parser in read mode. A manifest with an out-of-bundle entry and an accessible target is required. The reachable operation is an out-of-bundle read for hashing, with a checksum disclosed in the report and a possible false assertion of in-bundle integrity. The reply exposes checksums only. [Evidence MCP handler][mcp-verify] · [Verification result][verifier-entry]
- **Existing controls and negative controls.** Missing manifests and malformed rows fail verification. Syntax checks do not establish file containment. The existing writer path-escape test supplies an on-disk artifact already inside the bundle and permits writer success. It does not exercise the independent reader boundary. [Verifier tests][verifier-tests] · [Writer control][writer-path-test]
- **Required regression.** Exercise the registered verify route with a controlled bundle and an instrumented file boundary. Invalid path forms must produce an integrity failure with zero out-of-root opens. A valid nested entry and the existing corrupt-manifest case should retain their outcomes.
- **Minimal remediation and dependencies.** Validate and canonicalize every manifest entry before file access, require a true descendant of the canonical bundle root, and resolve it through the no-follow filesystem control in **2/8**. **3** independently protects selection of the bundle root itself.

### 2. Reparse-point files and uninspected bundle paths

- **Verdict, confidence, severity, priority.** PARTIALLY CONFIRMED · High confidence · Medium severity · P0. The coverage gaps are explicit. The claim that a linked file anywhere passes both components is broader than the code supports.
- **Invariant and evidence.** Evidence reads and writes must stay within the run-owned bundle and refuse reparse points. The writer checks descendants of `artifacts/`. That misses the bundle root, the `artifacts/` directory itself, and paths elsewhere in the bundle. The verifier checks directory attributes after reading the checksum manifest and opening listed files. It does not check file links. Finalize reads the persisted Completion before calling the writer. [Evidence requirements][issue09] · [Writer link check][writer-links] · [Verifier directory check][verifier-links] · [Completion read][completion-read] · [Finalize caller][evidence-finalize]
- **Reachability and impact.** The finalize and verify handlers take a run ID. An affected link requires local influence over the selected bundle, or a bundle already containing one, plus access to its target. Unchecked links can cause evidence or Completion reads from outside the bundle. A linked file under a directory the verifier later flags can already have been opened even though verification ultimately fails. [Evidence MCP handlers][mcp-finalize] · [Verifier reads][verifier-entry]
- **Existing controls and negative controls.** The writer rejects file and directory links it actually encounters under `artifacts/`. The junction tests cover a directory under `artifacts/`. An existing `redaction.json` destination also blocks the writer's non-overwriting move, so that example cannot be treated as a successful commit. [Existing junction tests][reparse-tests] · [Writer move][writer-move]
- **Required regression.** With a controlled filesystem boundary, check root and nested file links, a linked bundle or artifacts root, and ordinary contained files. Assert rejection before Completion reads, hashing, or cleanup touch an unapproved object.
- **Minimal remediation and dependencies.** Use the same no-follow inventory for the validated root, its components and entries, including direct manifest and Completion opens. Treat an unreadable or unclassifiable link attribute as a failure. **8** is the traversal-order facet of the same defect. **1** and **3** provide lexical entry and root selection checks.

### 3. Run identifiers are used as filesystem paths

- **Verdict, confidence, severity, priority.** CONFIRMED · High confidence · High severity · P0. The named MCP handlers reach fixed-name reads and writes without a canonical ID boundary.
- **Invariant and evidence.** Only a server-issued run ID may select its evidence directory, and a loaded record must belong to that ID. The run loader joins the request ID before reading `run.json`. Run mutations load by the request ID and write using the record's embedded `RunId`. Evidence Verify resolves the directory directly without loading a run. Finalize and the Completion store use the same unchecked path construction, and Execute constructs its output root again in MCP. These are distinct sinks of one missing run-ID guard. [Run read][run-get] · [Run write and path helpers][run-transform] · [Evidence verify and root][evidence-verify] · [Completion root][completion-root] · [MCP Execute][mcp-execute]
- **Reachability and impact.** `research_run_get` and `research_evidence_verify` are read tools. The former requires a readable, compatible `run.json`. The latter requires a readable directory and reaches verification independently of a run record. Start, cancel and acknowledgement calls have state and argument prerequisites, and an out-of-root write via `TransformAsync` additionally depends on the embedded ID. Finalize requires a terminal run and a readable Completion. Execute checks the resolved profile and run state. The confirmed effects concern manifests, completion records, and evidence outputs at unintended locations, within the process's permissions. [Run MCP handlers][mcp-run] · [Finalize guards][evidence-finalize] · [Runner checks][runner-state]
- **Existing controls and negative controls.** Plan generates a UUIDv7. Empty and missing IDs fail, and the execute gate blocks a planned run with missing confirmations. The missing-run finalization test asserts no bundle creation. These cases establish ordinary failures and do not constrain an externally supplied path-shaped identifier. [Run plan][run-plan] · [Run MCP tests][mcp-run-tests] · [Missing-run test][mcp-evidence-missing]
- **Required regression.** Use the registered read and write surfaces with a file-access spy. Cover rejection before filesystem access, valid canonical IDs, missing valid IDs, stored-ID mismatch, and the same resource key for any equivalent identifier spelling the API accepts.
- **Minimal remediation and dependencies.** Resolve and validate the typed run ID once at the Core boundary, constrain the directory to the configured root, and bind hydrated identities and all writes to that resolved record. Derive output paths from the same resolver in MCP, run persistence, Completion storage, and evidence. **4** is a separate instance of the same identifier policy gap. Do this before transaction keys for **7**, **10**, and **13**. **1** and **2/8** cover different inputs.

### 4. Lab identifiers can select an unintended workspace

- **Verdict, confidence, severity, priority.** CONFIRMED · High confidence · High severity · P0. The delete target is computed from the caller ID after a manifest load that has no containment or identity check.
- **Invariant and evidence.** Lab reads and teardown must be limited to the server-owned workspace and its resources. Lab Get uses the unchecked ID to choose a `lab.json` and accepts the deserialized record without matching its identity. Destroy derives the recursive deletion directory from the same request ID and selects VM and disk operations from persisted fields. [Lab layout][lab-layout] · [Reset requirements][issue07] · [Lab Get][lab-get] · [Workspace resolver][lab-path] · [Destroy][lab-destroy]
- **Reachability and impact.** `research_lab_get` takes the ID in read mode. An enabled management session can reach Destroy with a compatible readable manifest, a non-Destroyed state, the required confirmation key, and sufficient host rights. The code can remove an unintended directory tree or target resources outside the planned lab. Missing or malformed manifests stop the operation. Backend errors recorded during teardown do not prevent the recursive deletion attempt. [Lab MCP handlers][mcp-lab-destroy] · [Teardown handling][lab-destroy]
- **Existing controls and negative controls.** Plan issues UUIDv7 lab IDs, Destroy checks a confirmation key, and terminal labs short-circuit. The confirmation tests use a valid workspace and test the key. None authenticates that the chosen directory and loaded resource identities belong to the intended lab. [Lab plan][lab-plan] · [Wrong-key test][mcp-lab-tests] · [Unknown-lab test][lab-notfound-test]
- **Required regression.** For the registered get and mutator paths, assert that invalid and mismatched IDs never reach backend calls or recursive removal. Use fake VM and file operations, then keep a success case for teardown of the genuine owned workspace and its owned disk.
- **Minimal remediation and dependencies.** Resolve a canonical lab ID under the workspace root, reject record-ID and resource-identity mismatches, and bind backend and deletion targets to validated ownership. Apply the same validation to reads and checkpoint callers. **3** can share the resolver primitives. **5**, **9**, **11**, **12**, and **NEW-001** rely on this lab boundary for their final qualification.

### 5. Baseline parent is not bound to the approved image

- **Verdict, confidence, severity, priority.** PARTIALLY CONFIRMED · Medium confidence · Medium severity · P1. Missing baseline ownership and identity checks are established. Native acceptance and later deletion of a particular foreign parent chain are configuration-dependent.
- **Invariant and evidence.** The plan should use the pinned, read-only baseline and keep it independent of disposable workspaces. MCP planning accepts a path and the lab service records it. Create sends this value to the disk backend. The storage service does require fully qualified paths, canonicalizes them, checks the VHDX family and existence, and supplies the parent to Hyper-V. It does not enforce the profile's baseline hash, reject another lab's writable disk as a parent, or apply a research baseline path policy. The current preflight evaluator checks readability without checking image identity. [Baseline and preflight requirements][issue04] · [Lab plan and create][lab-plan] · [Storage checks][storage-diff] · [Path normalization][storage-path] · [Base-image preflight][preflight-image]
- **Reachability and impact.** A management caller can choose a parent when planning and reach the disk backend when creating a permitted lab. Hyper-V must accept the disk and the host must be able to access it. The supported risk is unexpected dependency on an unpinned or disposable parent and loss of reproducibility or availability if that dependency changes. The repository describes child writes as landing in the differencing disk. Parent writes and guaranteed deletion through Hyper-V file locks are unsupported by this evidence. [Lab plan handler][mcp-lab-plan] · [Disk ownership contract][lab-layout] · [Disk backend][backend-disk]
- **Existing controls and negative controls.** Native storage rejects missing or unsupported paths. The lab's normal teardown test leaves an independent base image untouched, and the saved Hyper-V run used a designated read-only base. Those controls do not establish baseline identity at provisioning time. [Base-image teardown test][base-test] · [Saved Windows results][win-trx]
- **Required regression.** With a fake backend, assert that an approved pinned baseline reaches provisioning and a disk owned by a disposable lab or a changed baseline is rejected before any disk mutation.
- **Minimal remediation and dependencies.** Bind the actual canonical parent to the profile's pinned image and its authorization policy at create time. Enforce workspace exclusion and link/identity checks. Apply the configured VHD path policy while retaining support for independently approved researcher baselines. Coordinate with **4** and **NEW-001**. The storage extension and existence checks can stay in their existing layer.

### 6. Independent hashes permit inconsistent evidence records

- **Verdict, confidence, severity, priority.** CONFIRMED · High confidence · Medium severity · P1. Both hashing passes and the verifier's narrower comparison are explicit. The inconsistency requires a file change between reads.
- **Invariant and evidence.** An artifact's committed inventory record and checksum entry must describe the same bytes. The writer hashes an artifact into `evidence-manifest.json`, releases the file, then hashes the tree again into `manifest.sha256`. The verifier compares flat checksum rows with files and does not reconcile the nested artifact records with those rows. [Evidence artifact record][artifact-record] · [Inventory hashing][writer-inventory] · [Checksum hashing][writer-checksums] · [Verifier comparison][verifier-entry] · [Evidence ADR][adr]
- **Reachability and impact.** Named finalization reaches both passes and Verify can accept a flat checksum-consistent bundle whose inner inventory is stale. The change requires another writer with access during the finalization window. The synchronous runner and its Cleanup stage ordinarily finish before finalization, so the exported review's routine late adapter-write example was not established. [Runner cleanup and Completion][runner-completion] · [Terminal guard][evidence-finalize]
- **Existing controls and negative controls.** The file share mode applies per open, the manifest is published last, and ordinary post-commit byte tampering is detected. The existing writer and MCP tests cover static evidence and post-commit changes. They do not assert consistency across the two hash passes. [Writer hash open][writer-checksums] · [MCP evidence control][mcp-evidence-test]
- **Required regression.** Use deterministic fixture I/O to exercise an artifact changing during finalization. The operation must commit a consistent inventory or refuse the commit. Also check that Verify rejects a controlled bundle with conflicting inner and outer artifact entries, while a stable bundle verifies.
- **Minimal remediation and dependencies.** Build both records from one validated artifact inventory and one stable digest per artifact. Coordinate publication with file stability, and reconcile the inner inventory with the verified rows. Use the safe traversal from **1/2/8** and the Completion publication contract in **7**.

### 7. Completion storage permits replacement

- **Verdict, confidence, severity, priority.** PARTIALLY CONFIRMED · High confidence · Medium severity · P1. Repeatable replacement is established at the store boundary. A caller-controlled replacement payload through a registered tool was not established.
- **Invariant and evidence.** Finalization must consume the authoritative Completion from the execution for that run. `SaveAsync` serializes a sidecar, deletes an existing Completion, then moves the sidecar into place. It checks neither prior publication nor the evidence commit marker. The delete and move also leave a gap if publication fails. [Completion definition][glossary] · [Store publication][completion-save] · [Finalization consumption][evidence-finalize]
- **Reachability and impact.** The only production save caller found is the runner. Finalization accepts a run ID and reads from the store. A repeat internal save can replace the record or leave it absent. Multiple MCP processes sharing a root are outside the in-process claim and would need concurrent execution or another valid writer for this effect. The report does not establish that a normal sequential MCP retry can replace a terminal run's Completion. [Runner claim][runner-claim] · [Runner save][runner-completion] · [Core API policy][api-policy] · [Bundled contract][api-contract]
- **Existing controls and negative controls.** Same-process execution claims and the terminal-state guard stop ordinary repeat execution on the same ID. Finalize rejects a missing Completion and an existing commit marker, which does not make the store write-once. Existing tests cover one successful save, duplicate execution and repeat finalization. [Run Completion test][run-e2e-save] · [Service evidence controls][finalize-tests] · [Terminal guard][runner-state]
- **Required regression.** Publish a Completion twice through the store with controlled fixture records. The original record must remain intact, and a save after bundle commit must conflict. Exercise parallel publications and the ordinary runner-to-finalize path.
- **Minimal remediation and dependencies.** Publish Completion once using exclusive publication, preserve the original record on retries, and coordinate the commit-marker check with finalization. Use canonical identity from **3** and the execution and state publication work in **10/13/14**. **6** then consumes stable completion evidence.

### 8. Recursive traversal precedes reparse-point refusal

- **Verdict, confidence, severity, priority.** PARTIALLY CONFIRMED · High confidence · Medium severity · P0. Unsafe traversal order is established. Exact traversal depth, exception type, and resource use on Windows were not measured.
- **Invariant and evidence.** The filesystem walk must screen links before descending or touching files. The writer recursively discovers stale sidecars before its artifacts check and outside its rollback block. Its subsequent enumeration and checksumming also use recursive search. The verifier starts with a recursive sidecar scan, and finalization separately traverses artifacts for its receipt. The installed .NET 11 reference documentation states that `SearchOption.AllDirectories` includes reparse points. [Initial writer scan][writer-links] · [Writer enumeration][writer-enum] · [Verifier scan][verifier-scan] · [Receipt count][receipt-count] · [.NET reference documentation][dotnet-enum]
- **Reachability and impact.** Finalize and Verify reach these traversals when the selected bundle exists and the applicable earlier gates pass. A link requires influence over that bundle or an existing unsafe link. Confirmed consequences are unauthorized traversal and potentially expensive enumeration or an early I/O failure. The early writer cleanup also attempts to remove matching sidecars it enumerates. The static order does not establish that an ordinary detected junction under `artifacts/` is hashed before refusal. A perpetual hang and the exported exact error string are unproven. [Finalize gates][evidence-finalize] · [Writer order][writer-links] · [MCP error handling][toolreply]
- **Existing controls and negative controls.** The ordinary junction tests assert refusal or reporting, with an inconclusive path on unsupported hosts. They do not assert that the enumeration stayed within the root before it rejected the link. [Existing junction tests][reparse-tests]
- **Required regression.** Use a bounded filesystem fixture or enumerator spy. Assert that linked directories are surfaced at their parent, that the walker never descends into them, and that cleanup and receipt work use the same safe inventory. Include a normal nested tree as the control.
- **Minimal remediation and dependencies.** Implement the single no-follow filesystem policy from **2**, checking entries before queuing descendants and before any read, cleanup, or receipt enumeration. Add cancellation and explicit error reporting to the bounded walk. **2 and 8 are one defect for remediation accounting**. This control follows validated root selection from **3**.

## Correctness findings

### 9. Partial teardown is persisted as Destroyed

- **Verdict, confidence, severity, priority.** CONFIRMED · High confidence · High severity · P1. The state transition and retry short-circuit are both unconditional once the method reaches its final write.
- **Invariant and evidence.** `Destroyed` should represent completed cleanup. A failed cleanup must remain discoverable and retryable. Destroy continues from VM teardown and disk deletion failures to workspace removal, records their errors in `StateReason`, and returns the persisted `Destroyed` record. A later call returns success without trying cleanup again. [Reset requirements][issue07] · [Destroy state and operations][lab-destroy]
- **Reachability and impact.** An enabled `research_lab_destroy` call on an owned lab can encounter a backend or filesystem failure. If the final manifest write succeeds, a VM, disk, or workspace residue may be left behind and ordinary repeat teardown cannot reconcile it. The result can be a successful API response with a warning reason. The production backend translates unregistration and file deletion results, but it has no control over the lab's terminal state. [Lab destroy handler][mcp-lab-destroy] · [VM and disk backend][backend-destroy]
- **Existing controls and negative controls.** Missing VMs and absent disks are treated idempotently by the backend. The existing test checks two calls after a fully successful destroy, and the confirmation test exercises arguments. Neither covers a partial first call. [Teardown test][destroy-test] · [Confirmation test][mcp-lab-tests]
- **Required regression.** Inject separate VM, disk, and workspace cleanup failures. Check that owned-resource pointers survive, the first response reports incomplete cleanup, retry rechecks and finishes the remaining work, and a retry after full success is harmless.
- **Minimal remediation and dependencies.** Persist a cleanup-pending or failed state and enough ownership information for retry. Confirm VM unregistration before disk or workspace removal when those resources might still be in use. Verify an indeterminate outcome before replay. Keep terminal idempotence for completed destruction. **4** supplies ownership, **11** supplies lab serialization, and **14** protects durable state.

### 10. Cancellation can leave a run without terminal evidence

- **Verdict, confidence, severity, priority.** PARTIALLY CONFIRMED · High confidence · Medium severity · P1. The cancellation gap is real. The reported permanent refusal to re-execute a still-Running run is contradicted by the runner.
- **Invariant and evidence.** After execution acquires the run, cancellation must have a recorded outcome and bounded cleanup. Cancellation thrown in the step loop or during cleanup escapes before the terminal transition and Completion save. The outer `finally` releases the execution claim. The runner explicitly accepts `Running`, and `CancelAsync` can transition it to `Cancelled`. [Run lifecycle][issue05] · [Runner claim][runner-claim] · [Cancellation checks][runner-loop] · [Completion path][runner-completion] · [Cancel transition][run-cancel]
- **Reachability and impact.** Cancellation reaching `research_run_execute` after start can leave `Running` without a Completion, or leave a partial manifest if persistence is interrupted. The MCP wrapper forwards request cancellation for ordinary calls. With an explicit journal key, cancellation of the wait leaves execution attached to host shutdown. A fresh invocation can re-enter a still-Running run. A separate cancel can update run state, but it does not create the missing Completion. Finalization blocks running runs and requires a persisted Completion for terminal runs. [MCP Execute][mcp-execute] · [Journal token routing][journal-token] · [Running entry branch][runner-state] · [Finalize prerequisites][evidence-finalize]
- **Existing controls and negative controls.** The cancellation test passes an already-cancelled token to a stub service and checks exception propagation. A different test explicitly accepts a run already in `Running`. Existing persistence tests establish the success path, and the finalization guard prevents committing without Completion. [Cancellation test][runner-cancel-test] · [Running control][runner-running-test] · [Success persistence][run-e2e-save]
- **Required regression.** Cancel a controlled adapter after a real, isolated run reaches `Running`. Assert bounded cleanup, terminal outcome and timestamp, a durable matching Completion or explicit recoverable state, claim release, and consistent finalization. Cover cancellation before start and cancellation of a journaled wait separately.
- **Minimal remediation and dependencies.** Record cancellation and clean up only touched adapters with a bounded token independent of the cancelled request. Observe all persistence outcomes. Make terminal state and Completion publication retry-safe before reporting completion to the caller. Coordinate **7**, **13**, and **14** under the canonical run identity from **3**.

### 11. Checkpoint limits and lab transitions race

- **Verdict, confidence, severity, priority.** CONFIRMED · High confidence · Medium severity · P1. The checkpoint cap is checked outside the backend operation. Two permitted calls can both proceed from the same last available slot.
- **Invariant and evidence.** A lab may not exceed its policy cap, and state-dependent mutations must use a consistent lab state. The service reads the manifest, lists checkpoints, checks the cap and name, creates a snapshot, and reads back the result without a shared lab transaction. Create, start, stop, restore, and destroy use the same separate read/check/act/write pattern for lab state. The underlying VM snapshot lock covers snapshot operations only. [Limit contract][cap] · [Checkpoint service calls][lab-checkpoint] · [Backend snapshot sequence][backend-checkpoint] · [Core snapshot lock][core-checkpoint-lock]
- **Reachability and impact.** Distinct management calls to `research_lab_checkpoint_create` on the same lab can each pass the application check before either creates. The journal's request-key handling is not a per-lab quota lock. Even if Hyper-V serializes snapshot creation, both application admissions have already occurred. Extra snapshots or ambiguous identification of the newly made snapshot are possible. The name check also has a race, while actual duplicate names depend on the backend's validation. [Checkpoint MCP handler][mcp-lab-checkpoint] · [Request journal][journal] · [Backend result identification][backend-checkpoint]
- **Existing controls and negative controls.** Sequential cap, duplicate-name and wrong-state cases are covered. Hyper-V uses its own VM write lock and the backend reads the new snapshot back. These controls do not reserve capacity or lab state across independent MCP calls. [Checkpoint regression tests][checkpoint-tests] · [Core snapshot lock][core-checkpoint-lock]
- **Required regression.** Drive two distinct management calls with an instrumented backend at one remaining checkpoint slot. Require one mutation and one policy refusal. Check same-name contention and a lab lifecycle overlap using a deterministic barrier and verify the durable state.
- **Minimal remediation and dependencies.** Serialize the entire per-lab decision and mutation against canonical identity. Reserve or revalidate capacity inside that boundary and handle races with external Hyper-V writers where supported. **4** precedes the lock key, **14** protects persistence, and **15** supplies the effective cap. **9** and **12** can use the same lab transition boundary.

### 12. Lab restore does not reconcile the final VM state

- **Verdict, confidence, severity, priority.** PARTIALLY CONFIRMED · Medium confidence · Medium severity · P2. The missing reconciliation is explicit. The advertised successful Running-to-Off scenario overlooks the normal restart path in Core.
- **Invariant and evidence.** The lab record must support subsequent lifecycle decisions using the observed result of a restore. The lab restore method updates checkpoint ID and timestamp after success and never queries power. On a backend error it returns without updating the record. Core applies the snapshot and normally restarts a VM that was running or paused before restore. It can report a restart or state-read failure after applying the snapshot. Other initial power states skip the restart path. [Lab restore][lab-restore] · [Core pre-restore state][core-restore-before] · [Core resume and errors][core-restore-after]
- **Reachability and impact.** The enabled restore tool calls this path on a permitted lab and a checkpoint resolved for its VM. If the final state differs, or a restore has already changed the VM before reporting failure, the recorded state can diverge and later start/stop gates can refuse or choose the wrong operation. A successful production restore that leaves a previously Running VM Off was not established. [Restore handler][mcp-lab-restore] · [Core resume control][core-restore-after] · [Lab start gate][lab-start]
- **Existing controls and negative controls.** The restore confirmation and checkpoint lookup fence the requested operation. The lab unit test only checks the checkpoint ID, and the saved Hyper-V test exercises a backend round trip on a newly provisioned VM. Core tests explicitly exercise skip-restart and restart-failure branches. These are controls for their respective conditions rather than a lab-level post-state check. [Lab restore test][lab-restore-test] · [Core restore tests][core-restore-test] · [Windows round trip][win-roundtrip]
- **Required regression.** Use a backend fixture that returns an observed post-restore state. Check unchanged Running, a changed power state, and a restore-applied/restart-failed outcome. Assert persisted state and the next valid lab operation.
- **Minimal remediation and dependencies.** Query or return the observed post-restore state, then reconcile within the lab transaction. Represent an unknown or partially applied outcome explicitly and avoid replay until state is read back. Forcing `Stopped` on every successful restore would mislabel successful restart cases. Use **4**, **11**, and **14** for identity, serialization, and durable persistence.

### 13. Run state transitions can overwrite one another

- **Verdict, confidence, severity, priority.** CONFIRMED · High confidence · Medium severity · P1. The core lost-update defect stands. The evidence does not establish that the race makes Start accept a missing acknowledgement.
- **Invariant and evidence.** Run transitions and acknowledgement records must be based on the current manifest and retain prior committed updates. `TransformAsync` loads, transforms, and writes independently. Two updates can read the same Planned state and produce different replacement records. Sequential file opens can both succeed with stale snapshots despite exclusive handles during each write. [Run contract][issue05] · [Acknowledgement transform][run-ack] · [Run transaction boundary][run-transform]
- **Reachability and impact.** Distinct MCP acknowledgement, start, cancel, and execute operations can overlap on one run. Lost confirmations, stale state being written over a later transition, or a sharing error can result. Start still checks acknowledgements in the snapshot it reads. A simple race between start and acknowledgement does not prove a gate bypass. [MCP run tools][mcp-run] · [Start checks][run-start] · [Cancel][run-cancel] · [Request journal][journal]
- **Existing controls and negative controls.** The runner claim serializes execute attempts only. The journal recognizes repeated request keys, and the regression tests cover sequential confirmation, warning checks and a competing Execute. They do not cover distinct acknowledgements or an overlapping lifecycle transition. [Execution claim][runner-claim] · [Run gates and warnings tests][run-state-tests] · [Execution concurrency test][run-e2e-race]
- **Required regression.** Force two distinct acknowledgement requests to overlap with controlled scheduling, then read both records. Add a start/cancel overlap and ensure accepted transitions follow one valid ordering. Keep the missing-required-acknowledgement rejection as the negative control.
- **Minimal remediation and dependencies.** Protect the whole read/check/write transaction by canonical run ID or use durable compare-and-set when multiple processes can share the store. Apply it to runner and MCP transitions as well. **3** establishes the lock identity and **14** provides atomic replacement. **7** and **10** rely on this transition boundary.

### 14. Run and lab manifest writes can destroy the prior state

- **Verdict, confidence, severity, priority.** CONFIRMED · High confidence · High severity · P1. Both sinks truncate an existing file before serialization completes.
- **Invariant and evidence.** Failed or interrupted state publication must preserve the last committed run or lab record. Run and lab writers open the existing manifest with `File.Create` and then serialize into it with the request token. A failure after opening may leave an empty or partial record, which the next read rejects as malformed. A denial before the file opens leaves the existing bytes intact. [Run write][run-write] · [Lab write][lab-write] · [Run load][run-get] · [Lab load][lab-get]
- **Reachability and impact.** Named run and lab management operations write these manifests. Lab creation makes backend changes before writing `Provisioned`, and this persistence failure can leave live VM or disk state without a usable manifest. Run effects include lost transition and evidence bookkeeping. The concrete failure is corruption after truncation, independent of the lost-update race in **13**. [Create side effects and publication][lab-create] · [MCP create handler][mcp-lab-create] · [Run mutation][run-transform]
- **Existing controls and negative controls.** Exclusive file access protects only the open-write interval. Exception handling can report an error but cannot recover truncated bytes. Existing tests cover normal creation and controlled backend failure, and the evidence writer already uses a staging pattern for separate output files. [Lab create regression][lab-create-test] · [Run plan regression][accept-plan-test] · [Evidence staged write][writer-move]
- **Required regression.** Inject cancellation or a write failure after a sibling staging file begins serialization. Verify that both old manifests remain byte-identical and readable, and that successful replacement publishes one complete new document. Include a failed publish after a fake VM action and assert a recoverable state.
- **Minimal remediation and dependencies.** Write each manifest to its own same-directory staging file and publish with atomic replacement only after the write succeeds. Preserve the previous destination on failed publication and clean up the writer's own staging file. Couple durable external actions with recovery metadata. Implement after path ownership checks in **3/4** and alongside serialized state transitions in **11/13**.

### 15. Loaded settings are disconnected from production consumers

- **Verdict, confidence, severity, priority.** PARTIALLY CONFIRMED · High confidence · Medium severity · P1. The settings show/write surface and consumer wiring are separate. Restarting the MCP process alone will still initialize consumers from system defaults.
- **Invariant and evidence.** Effective policy should follow the agreed default, user, profile and run precedence in the actual operations that enforce it. The settings service loads and validates safety, limit and allowed-value overlays. MCP wires the resolver, lab service and hash adapter with their default constructors, and registers `ResearchSettings.Default` for run, evidence and Completion services. The resolver can compute a profile-specific effective snapshot, which does not fix consumers wired to defaults. [Settings precedence][issue13] · [Settings loader][settings-loader] · [Production wiring][di] · [Profile effective settings][profile-settings] · [Adapter input cap][hash-cap]
- **Reachability and impact.** Selected `research_settings_*` handlers can persist safety and allowed-value changes or report loaded limits. A management call that uses the consumer services still uses defaults for decisions such as the checkpoint and adapter caps. The MCP toolset has no limit setter, so the exported example of raising that cap via a named settings tool is unsupported. Path configuration is not composed by the current loader. Run planning also supplies no findings to the run state machine, limiting end-to-end warning enforcement. [Settings MCP handlers][mcp-settings] · [Run plan handler][mcp-run] · [Lab cap check][lab-checkpoint]
- **Existing controls and negative controls.** The standalone loader validates overlays, rejects invariant overrides, and correctly merges supported limits. The settings tests assert write/read behavior within that service. They do not use the same live MCP registration to prove that a subsequent operation consumes the new policy. [Settings write controls][settings-service] · [Loader limit tests][settings-load-tests] · [Settings service tests][settings-service-tests]
- **Required regression.** Through production-style MCP wiring and an isolated overlay root, apply an allowed safety or allowed-value change and observe the next validation decision. Verify checkpoint and adapter behavior with a controlled limit overlay, and require a warning record where the policy calls for acknowledgement. Cover default, invalid or invariant override, and restart behavior.
- **Minimal remediation and dependencies.** Make policy consumers take a validated, coherent effective snapshot for the operation or pin one to the plan with explicit refresh semantics. Connect its findings to run planning and keep storage roots stable for existing IDs. Retain hard invariants and fail closed on invalid policy. Coordinate with **5**, **11**, and **NEW-001** for final policy qualification. A settings refresh alone does not add host preflight.

## Additional verification

### NEW-001. Lab create reaches provisioning without host preflight

- **Verdict, confidence, severity, priority.** CONFIRMED · High confidence · Medium severity · P0. The named handler, Core service, production wiring, and downstream backend make the missing gate explicit.
- **Invariant and evidence.** Ticket 06 requires a current passing preflight associated with the exact plan before provisioning. The MCP create handler forwards a lab ID. Core loads the manifest, requires `Planning`, rejects networked mode, and proceeds to workspace and differencing-disk operations, followed by VM creation. Its constructor takes a backend and settings. No research preflight evaluator or plan-bound result participates in this call chain. The evaluator separately returns findings for supplied host capabilities, and `HasBlockingErrors` must be acted upon by a caller. [Create spec][issue06] · [Handler][mcp-lab-create] · [Create sequence][lab-create] · [Production wiring][di] · [Preflight evaluator][preflight] · [Blocking result][preflight-result]
- **Reachability and impact.** A permitted management caller with a supported, Planned lab reaches the disk backend even when no research preflight was recorded. On a functional host, this can start resource changes absent the planned memory and disk headroom checks or the required baseline identity decision. The adapter runner's `preflight` step checks adapter inputs and is a separate later operation. [Create sequence][lab-create] · [Adapter preflight][runner-adapter-preflight]
- **Existing controls and negative controls.** Networked labs stop before any backend operation. The storage backend checks the disk arguments, and generic VM creation checks Hyper-V readiness after entry to the research backend path. Those checks cover specific failures. The standalone evaluator tests cover unavailable Hyper-V and inconclusive resources, while lab happy-path tests issue no evaluated report. [Networked rejection and creation tests][lab-create-test] · [Storage checks][storage-diff] · [Generic Hyper-V readiness][vm-create-check] · [Preflight tests][preflight-tests]
- **Required regression.** Exercise the registered plan/create path using stub host capabilities and an instrumented backend. Missing, stale, mismatched, inconclusive, or blocking preflight must cause zero provisioning calls. A current passing result bound to the chosen plan and baseline must allow the expected calls. Keep networked refusal as a separate control.
- **Minimal remediation and dependencies.** Make Core own the gate before any provisioning side effect. Obtain trustworthy host facts for the actual workspace and baseline, enforce the result, and bind it to the lab plan, host, baseline identity, and relevant policy. Recheck freshness or evaluate immediately before create. **4** establishes the lab identity. **5** supplies baseline identity and **15** supplies effective policy for complete qualification. The basic fail-closed gate can be implemented before those follow-on checks.

## Shared causes and dependencies

| Findings | Relationship | Accounting and completion condition |
|---|---|---|
| 2, 8 | Bundle readers, writers and cleanup lack a shared no-follow walk that starts at a trusted root. | One defect. Cover both unchecked file/root links and traversal before rejection. |
| 1, 3, 4 | Paths cross trust boundaries in manifest entry names, run IDs and lab IDs. | Share containment primitives. Retain separate checks for the entry parser, evidence root selector and lab workspace selector because each consumes a different input and reaches different operations. Count the four run/evidence call sites in 3 together. |
| 6, 7 | Finalization needs stable artifact bytes and an authoritative Completion. | One consistent finalization protocol has two independent properties. Verify both stable digest inventory and write-once Completion publication. |
| 11, 13, 14 | Lab admission and run updates are concurrent. Both also write manifests in place. | Lab and run transactions require their own resource keys. Count the two truncating writers under 14 once. Atomic file replacement and transaction serialization address distinct failures. |
| 9, 10, 12 | State must describe the outcome of a side effect, including cancellation, partial completion, and unknown results. | Use the durable state controls above. Retain distinct cases for lab teardown, run cancellation, and checkpoint restoration. |
| 5, 15, NEW-001 | Baseline identity, effective policy, and host preflight converge at lab admission. | Verify each input to the gate. A fresh host report still needs the approved parent and effective policy. |

## Dependency-ordered remediation plan

1. **Close exposed path boundaries.** Implement the shared canonical ID and ownership policy for **3** and **4**, the independent manifest-entry control for **1**, and the single no-follow inventory for **2/8**. Verify all registered read and management routes using controlled fixtures and zero-access assertions on rejected inputs. Include evidence pre-read, pre-cleanup, and publish checks.
2. **Put the host gate on the production create path.** Enforce **NEW-001** after validated lab selection and before disk or VM mutation. Qualify the full path with approved baseline binding from **5** and a validated effective policy from **15**. Preserve networked refusal and downstream storage safeguards.
3. **Make run and lab persistence safe under interruption and contention.** Land **14** with same-directory atomic publication. Use canonical resource keys to cover lab and run transitions in **11** and **13**, covering the read, policy decision, side effect, and durable result as applicable. Verify checkpoint policy using the effective limit from **15**.
4. **Repair cleanup and cancellation against the durable state.** Address **9** after lab ownership and transaction work. Establish write-once Completion and finalization coordination for **7**, then use it for **10**. After lab serialization and durable writes, reconcile restore outcomes for **12**.
5. **Qualify finalization and verification together.** Address **6** with a shared safe inventory, stable artifact contents and a consistent evidence manifest. Require inner and outer record agreement and consistent recovery across completion, finalization, retries, and interrupted writes.
6. **Reconcile the release evidence.** Run the focused defensive regressions, the authorized disposable Windows integration cases, and the current Core and MCP suites when implementation work is complete. Check both registered MCP access modes, attribute the 11 historical MCP failures and any skips, and require evidence that the supported findings and the remaining proof gaps are resolved before full qualification.

[claude]: <C:/sandbox-tools/ExHyperV/.scratch/research-workbench/review-claude.md:186>
[labels]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Infrastructure/Diagnostics/LogRecord.Labels.cs:458>
[core-trx]: <C:/sandbox-tools/ExHyperV/.cache/1x/core-tests/results/win-x64/20261229-172017-e806fea5/tests.trx:1890>
[handoff-tests]: <C:/sandbox-tools/ExHyperV/HANDOFF.md:156>
[win-trx]: <C:/sandbox-tools/ExHyperV/.cache/1x/core-tests/results/win-x64/20261229-154615-6fcfcd05/tests.trx:8>
[registry]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/Hosting/ToolRegistry.cs:87>
[dispatch]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/Program.cs:303>
[http]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/Hosting/HttpAccess.cs:58>
[api-policy]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/Api/ApiPolicy.cs:32>
[api-contract]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/ExHyperV.Mcp.csproj:49>
[paths]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Abstractions/PathConfig.cs:16>
[issue04]: <C:/sandbox-tools/ExHyperV/.scratch/research-workbench/issues/04-research-preflight.md:10>
[issue05]: <C:/sandbox-tools/ExHyperV/.scratch/research-workbench/issues/05-run-lifecycle-and-manifest.md:10>
[issue06]: <C:/sandbox-tools/ExHyperV/.scratch/research-workbench/issues/06-lab-plan-and-create.md:12>
[issue07]: <C:/sandbox-tools/ExHyperV/.scratch/research-workbench/issues/07-lab-reset.md:33>
[issue09]: <C:/sandbox-tools/ExHyperV/.scratch/research-workbench/issues/09-evidence-bundle-writer-and-verifier.md:36>
[issue13]: <C:/sandbox-tools/ExHyperV/.scratch/research-workbench/issues/13-togglable-gates-with-warnings.md:28>
[adr]: <C:/sandbox-tools/ExHyperV/docs/adr/0001-evidence-integrity-only-no-provenance.md:21>
[glossary]: <C:/sandbox-tools/ExHyperV/GLOSSARY.md:7>
[verifier-entry]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchEvidenceVerifier.cs:99>
[verifier-open]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchEvidenceVerifier.cs:181>
[verifier-links]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchEvidenceVerifier.cs:142>
[verifier-scan]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchEvidenceVerifier.cs:35>
[mcp-verify]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/Tools/ResearchEvidenceTools.cs:43>
[mcp-finalize]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/Tools/ResearchEvidenceTools.cs:35>
[verifier-tests]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchEvidenceVerifierTests.cs:93>
[writer-path-test]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchEvidenceBundleWriterTests.cs:162>
[writer-links]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchEvidenceBundleWriter.cs:48>
[writer-move]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchEvidenceBundleWriter.cs:267>
[writer-inventory]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchEvidenceBundleWriter.cs:150>
[writer-checksums]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchEvidenceBundleWriter.cs:282>
[writer-enum]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchEvidenceBundleWriter.cs:332>
[completion-read]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchCompletionStore.cs:61>
[completion-save]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchCompletionStore.cs:28>
[completion-root]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchCompletionStore.cs:93>
[evidence-finalize]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchEvidenceService.cs:40>
[evidence-verify]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchEvidenceService.cs:116>
[receipt-count]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchEvidenceService.cs:91>
[reparse-tests]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchEvidenceReparsePointTests.cs:39>
[run-plan]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchRunService.cs:35>
[run-get]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchRunService.cs:65>
[run-ack]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchRunService.cs:109>
[run-start]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchRunService.cs:171>
[run-cancel]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchRunService.cs:261>
[run-transform]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchRunService.cs:314>
[run-write]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchRunService.cs:325>
[mcp-run]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/Tools/ResearchRunTools.cs:43>
[mcp-execute]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/Tools/ResearchRunTools.cs:86>
[runner-claim]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchAdapterRunner.cs:77>
[runner-state]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchAdapterRunner.cs:151>
[runner-loop]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchAdapterRunner.cs:197>
[runner-completion]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchAdapterRunner.cs:295>
[runner-adapter-preflight]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/ResearchAdapterRunner.cs:375>
[mcp-run-tests]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp.Tests/Research/ResearchRunToolsTests.cs:46>
[mcp-evidence-missing]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp.Tests/Research/ResearchEvidenceToolsTests.cs:116>
[mcp-evidence-test]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp.Tests/Research/ResearchEvidenceToolsTests.cs:37>
[run-e2e-race]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchRunEndToEndTests.cs:115>
[run-e2e-save]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchRunEndToEndTests.cs:151>
[runner-cancel-test]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchAdapterRunnerTests.cs:230>
[runner-running-test]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchAdapterRunnerTests.cs:335>
[run-state-tests]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchRunServiceTests.cs:80>
[finalize-tests]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchEvidenceServiceTests.cs:58>
[accept-plan-test]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchRunServiceTests.cs:44>
[lab-layout]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Abstractions/Lab.cs:16>
[lab-plan]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Labs/ResearchLabService.cs:40>
[lab-create]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Labs/ResearchLabService.cs:74>
[lab-start]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Labs/ResearchLabService.cs:147>
[lab-destroy]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Labs/ResearchLabService.cs:197>
[lab-get]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Labs/ResearchLabService.cs:246>
[lab-path]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Labs/ResearchLabService.cs:429>
[lab-checkpoint]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Labs/ResearchLabService.cs:274>
[lab-restore]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Labs/ResearchLabService.cs:338>
[lab-write]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Labs/ResearchLabService.cs:404>
[mcp-lab-plan]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/Tools/ResearchLabTools.cs:31>
[mcp-lab-create]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/Tools/ResearchLabTools.cs:46>
[mcp-lab-destroy]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/Tools/ResearchLabTools.cs:70>
[mcp-lab-checkpoint]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/Tools/ResearchLabTools.cs:100>
[mcp-lab-restore]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/Tools/ResearchLabTools.cs:118>
[mcp-lab-tests]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp.Tests/Research/ResearchLabToolsTests.cs:48>
[lab-create-test]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchLabServiceTests.cs:64>
[destroy-test]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchLabServiceTests.cs:197>
[base-test]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchLabServiceTests.cs:214>
[lab-notfound-test]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchLabServiceTests.cs:241>
[checkpoint-tests]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchLabServiceTests.cs:300>
[lab-restore-test]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchLabServiceTests.cs:350>
[backend-disk]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Labs/DefaultLabHyperVBackend.cs:23>
[backend-destroy]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Labs/DefaultLabHyperVBackend.cs:76>
[backend-checkpoint]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Labs/DefaultLabHyperVBackend.cs:130>
[storage-diff]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Management/VirtualMachines/Storage/VmStorageService.Differencing.cs:14>
[storage-path]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Management/VirtualMachines/Storage/VmStorageService.Inspection.cs:53>
[vm-create-check]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Management/VirtualMachines/Instances/Creation/VmCreateService.cs:218>
[core-checkpoint-lock]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Management/VirtualMachines/Checkpoints/VmCheckpointService.cs:207>
[core-restore-before]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Management/VirtualMachines/Checkpoints/VmCheckpointService.cs:760>
[core-restore-after]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Management/VirtualMachines/Checkpoints/VmCheckpointService.cs:817>
[core-restore-test]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/CheckpointCaptureTests.cs:104>
[win-roundtrip]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Integration/ResearchLabBackendIntegrationTests.cs:122>
[journal-token]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/Hosting/ToolRegistry.cs:375>
[journal]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/Hosting/InvocationJournal.cs:124>
[toolreply]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/Hosting/ToolReply.cs:494>
[artifact-record]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Runs/EvidenceManifest.cs:86>
[cap]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Abstractions/LimitPolicy.cs:23>
[di]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/Program.cs:259>
[mcp-settings]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Mcp/Tools/ResearchSettingsTools.cs:22>
[settings-loader]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Settings/ResearchSettingsLoader.cs:37>
[settings-service]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Settings/ResearchSettingsService.cs:34>
[profile-settings]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Profiles/ProfileResolver.cs:92>
[hash-cap]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Adapters/HashMetadata/HashMetadataAdapter.cs:85>
[settings-load-tests]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchSettingsLoaderTests.cs:191>
[settings-service-tests]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchSettingsServiceTests.cs:58>
[preflight]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Preflight/ResearchPreflightService.cs:28>
[preflight-image]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Preflight/ResearchPreflightService.cs:60>
[preflight-result]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core/Research/Abstractions/PreflightResult.cs:14>
[preflight-tests]: <C:/sandbox-tools/ExHyperV/src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchPreflightServiceTests.cs:36>
[dotnet-enum]: <C:/Program Files/dotnet/packs/Microsoft.NETCore.App.Ref/11.0.1/ref/net11.0/System.Runtime.xml:42123>
