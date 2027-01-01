# Prerequisites before live research provisioning

Status: **gate list**, mandatory. No lab may be provisioned, no binary
executed, and no VHDX mounted as a research base image until **every
item below** is satisfied in writing and reviewed by an entity
independent of the implementer. Per user decision 2026-12-30, the
walkthrough stops at this gate.

## 1. Remediation worklist gates

| Item | Current status | Must reach | Rationale |
|---|---|---|---|
| **R-01** canonical identity + ownership | VERIFIED | VERIFIED | Prevents planted manifests from redirecting operations to another lab's resources. |
| **R-02** manifest-entry containment | VERIFIED | VERIFIED | Prevents bundle entries escaping the owned folder. |
| **R-03** no-follow bundle inventory | REVIEW | VERIFIED (via reconciliation) | Prevents link-following during writer/verifier walks. Reconciliation note at `remediation/R-03-reconciliation.md`. |
| **R-04** preflight gate on create | VERIFIED | VERIFIED | Refuses provisioning when host facts are missing/stale. |
| **R-05** baseline image binding | BACKLOG (blocked by R-06) | VERIFIED | Pins the researcher-supplied VHDX sha256 into the lab manifest at create time. **Without R-05, two labs can share an `baseImage.id` + `version` with different underlying VHDX bytes undetected.** |
| **R-06** effective-settings wiring | PAUSED by user | Resumed and VERIFIED, OR explicitly scoped around | R-05, R-09 depend on R-06; cannot move until user unpauses. |
| **R-07** atomic manifest publication | REVIEW | VERIFIED (error-kind reconciliation + enum decision) | Prevents torn writes. Reconciliation note at `remediation/R-07-reconciliation.md`. |
| **R-08** per-run transaction | REVIEW | VERIFIED (ships with R-07 reconciliation) | Prevents lost updates on concurrent writes. Reconciliation at `remediation/R-08-reconciliation.md`. |
| **R-09** per-lab transaction + checkpoint cap | BACKLOG (blocked) | VERIFIED | Prevents checkpoint count exceeding the policy cap under races. |
| **R-10** partial teardown becomes retryable | BACKLOG (blocked) | VERIFIED | A destroy interrupted mid-flight must leave the lab in a retryable state, not a stuck non-terminal state. |
| **R-11** write-once completion | VERIFIED | VERIFIED | Prevents duplicate completion records. |
| **R-12** cancellation records terminal state | VERIFIED | VERIFIED | A cancelled run reaches a terminal state and persists completion. |
| **R-13** restore reconciles observed VM state | BACKLOG (blocked) | VERIFIED | After checkpoint restore, the manifest reflects the actual VM state. |
| **R-14** finalization digest consistency | VERIFIED | VERIFIED | Inner/outer manifest hashes agree at finalize + verify time. |
| **R-15** release-evidence qualification sprint | BACKLOG (gate) | VERIFIED | The 11 outstanding MCP failures are closed/attributed; live Hyper-V qualification complete. |
| **R-16** dedicated MCP per-call authorization | BACKLOG (P1) | VERIFIED | Dedicated `research_*` handlers consult `ApiPolicy.Demand` (or equivalent per-call gate), closing the walkthrough's observation that authorization today rests on source audit rather than runtime enforcement. **Required before any federated caller (ENOCH) reaches a provisioning tool.** |

## 2. Contract review + fingerprint gates

| Item | Current status | Must reach | Rationale |
|---|---|---|---|
| **catalog.json classification** for the ~113 new public Research members | Not performed (default-deny per user decision #1) | Per-member explicit `readOnly` / `navigationPath` / `toolGroup` entries, each cited to the Core method body | Required by the default-deny policy; makes `catalog.IsClassified` and `catalog.IsReadOnly` trustworthy signals the policy gate can key off. |
| **Independent security review** of the catalog diff | Not performed | Approved by a reviewer who did not author the entries | Per user decision #2. |
| **Contracts.sha256 resign** | Not performed; current file holds pre-Research fingerprint `4b4632c3...` | Updated to the live fingerprint after catalog + review | Per user decision #2: do not update until final generated contract + independent security review approved. |
| **Generator --check green** | Not performed since last public-surface shift | Green | Generator is fail-fast on first unregistered member; required before contract is "final". |

## 3. Isolation enforcement verification

| Item | Current status | Must reach | Rationale |
|---|---|---|---|
| **Declaring offline ≠ enforcing offline** | Declared in profile; enforcement at `ResearchLabService.CreateAsync` not runtime-verified | Live test case provisions an offline-profile lab, confirms Hyper-V switch is disconnected at the backend level, attempts outbound connectivity from guest, observes failure | User decision 2026-12-30. |
| **Preflight gate actually refuses on missing base image** | VERIFIED per R-04 regression | Verified in a live Hyper-V run against a real missing VHDX, not only against the mocked backend | Consistency with R-04 posture. |
| **Confirmation key enforcement** | Verified by unit tests for `destroy`, `restore`, `deleteCheckpoint` | Verified in a live run that each destructive op refuses the wrong key and accepts the right one | Confirms the surface promise in the tool descriptions. |
| **Integration flags are inert in offline mode** | Declared in `ProfileIntegration` doc strings | Live test confirms `clipboard=false`, `hostMounts=[]`, `usb=false`, `passthrough=[]`, `enhancedSession=false` actually reach Hyper-V config at lab create and are not silently promoted | Stops a config drift from loosening isolation. |

## 4. Base-image supply-chain gates

| Item | Current status | Must reach | Rationale |
|---|---|---|---|
| **Researcher-provided VHDX** | Not provided this session | VHDX file on host with a known, researcher-attested provenance: how it was built, which installer source, which patches, which sysprep flags | The base image is the privilege boundary — a tampered base yields a tampered lab. |
| **VHDX SHA-256** | Not computed | Computed, recorded in the overlay profile's `baseImage.sha256`, matched against a reference value | Identity-binding per R-05. |
| **Overlay profile authored** | Not authored | Dropped at `C:\Users\Dr34d\AppData\Local\ExHyperV\Research\profiles\windows-binary-triage.profile.json` with real `baseImage.{id,version,sha256,path}` | Replaces the three `REPLACE_ME` sentinels in the shipped template. |

## 5. Walkthrough state at the gate

- 10 of 10 read-only research tools demonstrated against this host on 2026-12-30 (HANDOFF §12).
- Non-mutation confirmed: `%LOCALAPPDATA%\ExHyperV\Research` does not exist.
- Zero destructive tools invoked.
- TestVM untouched.
- 11 MCP test failures still outstanding (R-15 scope).
- R-01, R-02, R-04, R-11, R-12, R-14 VERIFIED.
- R-03, R-07, R-08 in REVIEW with reconciliation notes authored this session.
- R-05, R-09, R-10, R-13, R-15, R-16 BACKLOG.

## 6. Escalation posture

- Any claim that an item above is "satisfied" without the written
  evidence it names is to be treated as an unverified claim.
- Any proposal to skip, weaken, or defer any item below item 5 is
  escalated to the user, not accepted by the implementer.
- Any request to provision a lab before every item is satisfied is
  refused by the implementer and the request logged in HANDOFF.md.
