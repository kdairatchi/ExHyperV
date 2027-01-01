# R-04: Enforce host preflight before provisioning

**Source finding IDs.** NEW-001 (`ResearchLabTools.cs:46` / Core
`ResearchLabService.CreateAsync`). ORACLE: CONFIRMED · High · P0.

**Confirmed root cause.** `research_lab_create` forwards the lab id to
`ResearchLabService.CreateAsync`, which loads the manifest, requires
`Planning`, rejects the networked mode, then proceeds straight to
workspace + differencing-disk + VM creation. No research preflight
evaluator or plan-bound preflight result participates in this call
chain. `ResearchPreflightService` exists and returns findings with
`HasBlockingErrors`, but no caller invokes it inside the create path
— the gate is unenforced.

**Status.** VERIFIED after independent source review and simulated
admission tests. Full Core passed 1,956 tests with 30 skips and no
failures. Full MCP passed 250 tests and reproduced the 11 checkpoint
failure names. Live Hyper-V qualification remains outstanding.

**Priority.** P0 (release gate).

**Dependencies.** R-01 supplies the canonical lab identity and owned
folder. R-05 qualifies baseline image identity. R-04 can qualify host
admission with the existing policy inputs.

**Affected files (planning only — do not edit yet).**
- `src/ExHyperV.Core/Research/Labs/ResearchLabService.cs` — inject
  `IResearchPreflightService` and require a current passing result
  before any backend side effect.
- `src/ExHyperV.Core/Research/Preflight/ResearchPreflightService.cs`
  — reuse the preflight evaluator and connect it to server-side host facts
  and the plan used for creation.
- `src/ExHyperV.Mcp/Program.cs` — DI wiring (register preflight in the
  create path).
- Possibly: add a `PreflightResult` snapshot field to the lab
  manifest so freshness can be re-checked before create.

## Acceptance criteria

- [x] The registered `research_lab_create` path enforces the gate inside
      Core. Load the owned plan, check the lab state, and preserve
      networked-mode refusal before collecting host facts. Use the existing
      tool arguments. Collect facts through the server and use the existing
      evaluator for the applicable host checks.
- [x] Bind the preflight decision to the canonical lab ID, plan fingerprint,
      host context, and measurement time. The evaluated plan and the plan
      consumed by the backend use the same profile and provisioning inputs,
      including resource requirements, actual workspace volume and base
      image path. Changing a bound input requires a new decision.
- [x] Require a current passing decision before creating a workspace,
      writing provisioning state, or invoking the disk or VM backend.
      Missing, stale, invalidly dated, foreign-host, wrong-plan, blocking,
      or inconclusive results fail closed. A provider failure also blocks
      create. Cancelled requests preserve the cancellation contract and
      stop before provisioning if cancellation wins before the first effect.
- [x] Use a documented freshness window or evaluate immediately at
      admission with a bounded lifetime for the host facts. Surface stable
      distinctions for missing, stale, mismatched and blocking preflight.
      Preserve evaluator warning behavior under the existing policy.
- [x] A current passing decision allows the existing order of disk creation,
      VM creation and publication of `Provisioned`. Preserve rollback when
      VM creation fails.

## Test seams and controls

Exercise `ResearchLabService.CreateAsync` with a controllable server-side
host-facts provider, preflight result, clock, and recording
`ILabHyperVBackend`. Record the evaluated paths and their resource inputs.
Use isolated existing workspaces to assert that blocked requests leave
planning state and workspace contents intact. Assert zero disk and VM
calls on every refusal. Use recording fakes for the registered MCP test and
assert that both missing and passing inputs reach the shared Core gate.

The positive control is a genuinely passing evaluation of the current plan
with normal backend call order and a persisted `Provisioned` record. The
negative controls are a supported lab with no passing preflight and a
networked lab rejected before the fact provider is called.

## Expected regressions

| Case | Expected result |
|---|---|
| Missing decision or unavailable fact provider | Refusal with no provisioning side effects. |
| Blocking evaluator result or inconclusive required capability | Refusal with the blocking or inconclusive reason and zero backend calls. |
| Expired report, invalid future timestamp or facts beyond their validity window | Stale or invalid result using the fake clock. Cover the expiry boundary. |
| Different lab ID, plan fingerprint, host context, base image path, workspace or resource inputs | Mismatch before any backend calls. |
| Networked lab or lab outside `Planning` | Existing refusal before the provider or evaluator is called. |
| Cancelled before admission | Cancellation before disk or VM creation. |
| Passing preflight with optional non-blocking findings | Pass under the existing policy. Assert measured context, disk then VM order, and `Provisioned`. |
| Passing preflight followed by VM creation failure | Existing disk cleanup and error state. |
| Registered `research_lab_create` with blocked and passing fixtures | Public error on denial and normal create result on admission. |

Run the existing preflight and lab-service tests, the focused MCP create
case, and Core and MCP qualification. Keep the opt-in
`CreateVmAsync_WithDifferencingDisk_SucceedsAndDestroyCleansUp` test as a
backend control. Its direct backend call is separate from proof of the
Core preflight gate. Record any host-dependent skip with its prerequisite.
