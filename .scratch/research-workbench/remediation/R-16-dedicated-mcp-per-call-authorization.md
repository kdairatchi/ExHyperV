# R-16: Dedicated MCP tool handlers must consult the policy gate

**Status**: **BACKLOG** — promoted from PROPOSED on 2026-12-30 by user
decision #5 of the ENOCH // ONE architecture approval. Per-call
authorization must be verified **before ENOCH federates with ExHyperV**.

**Source findings**:

- Prior-turn empirical finding (this reviewer's own audit): the 26
  dedicated `research_*` MCP tool handlers in
  `src/ExHyperV.Mcp/Tools/Research*Tools.cs` do not call
  `ApiPolicy.Demand` before invoking their Core services.
- Confirmed by the Spec-axis independent sub-agent review in the same
  turn: *"Research*Tools.cs handlers do not call ApiPolicy.Demand —
  intentionally. They are a dedicated tool surface gated at the Core
  service layer. ... Out of scope but worth flagging: `ApiPolicy.ReadOnly`
  does not reach the research destructive tools; if the host is launched
  `--access read`, `research_lab_destroy`/`restore`/`deleteCheckpoint`
  are filtered out at tool-listing time, but a direct invocation path
  that bypasses the listing filter would not be re-gated. Pre-existing
  design, not an R-01…R-08 regression."*
- User instruction in the ENOCH migration direction: *"Track the
  dedicated MCP per-call authorization concern as a proposed R-16
  remediation ticket."*

## Confirmed root cause

Two call paths reach Core through MCP, gated differently:

- **Reflective path** (`core_api_call`, `core_api_query`, `core_api_get`,
  `core_api_set`, `core_api_describe` in `ApiTools.cs`): calls
  `policy.Demand(member, write)` at `ApiPolicy.cs:47`. The gate checks
  `catalog.ContractReviewed`, `catalog.IsClassified`, `--access read`
  admissibility, iso-sandbox, VM allow-list, and write-scope rules.
- **Dedicated path** (26 `research_*` tools): calls service methods
  directly. `RegisteredTool.InvokeAsync` at `ToolRegistry.cs:326`
  performs input normalization, argument-key validation, console-session
  validation, and journal wrapping, but **does not** call `policy.Demand`
  on the Core member it is about to invoke.

Consequence: the `ContractReviewed` boolean advertised by
`--doctor` as the review gate does not apply to the dedicated path.
Empirically verified prior turn under
`--doctor --access read --toolsets research --loading all`:
`contractReviewed:false` AND 10 read-only research tools listed as
available in the same output.

## Priority

**P1 — authorization correctness, gating future federation.**

User decision #5 of the ENOCH // ONE approval (2026-12-30): "Promote
R-16 to the remediation backlog at P1. Per-call authorization must be
verified before ENOCH federates with ExHyperV." Additionally from
decision #3: "Do not treat tool-list visibility as sufficient
authorization enforcement." That ruling is what elevates this from P2
to P1 — the earlier P2 argument rested on tool-listing filter being a
sufficient first-line gate, which the user has now explicitly rejected.

## Dependencies

- **Hard**: the Contract Fingerprint resign (currently pending —
  proposed fingerprint
  `a70eb87563b8c250a1fb8840edc97f10035abdfadc16c0c8e421f4ef5e10ce19`,
  not written). R-16 rests on `catalog.ContractReviewed` being a
  meaningful signal, which requires the catalog to be current.
- **Soft**: the 11 outstanding MCP test failures HANDOFF flags. R-16
  will add tests; those existing failures should be stable red or
  stable green before R-16's new tests land.
- **Cannot start before**: the demonstrated-research-workflow
  walkthrough completes. The user's standing instruction.

## Affected files (planning estimate, not a prescription)

- `src/ExHyperV.Mcp/Hosting/ToolRegistry.cs` — the `RegisteredTool`
  wrapper is the obvious choke point if R-16 chooses the
  "intercept at the wrapper" approach.
- `src/ExHyperV.Mcp/Tools/ResearchSettingsTools.cs`,
  `ResearchProfileTools.cs`, `ResearchLabTools.cs`,
  `ResearchRunTools.cs`, `ResearchEvidenceTools.cs` — each tool body
  if R-16 chooses the "annotate each tool with a `[CoreBinding]`
  pointer and demand inside the wrapper" approach.
- `src/ExHyperV.Mcp/Api/ApiPolicy.cs` — may need a new
  `DemandTool(Type coreType, string methodName, bool write)` overload
  that does not depend on a reflected `MemberInfo` — since dedicated
  tools reach the Core method directly, the policy call should be
  cheap and not re-walk the catalog's reflected index.
- `src/ExHyperV.Mcp.Tests/Research/` — new tests per acceptance below.

## Acceptance criteria

- [ ] Every `research_*` tool invocation consults the policy gate
      before reaching its Core service. "Consults" means: the gate
      sees the Core type + method name + write/read intent and can
      refuse the invocation.
- [ ] A test proves that under `--access read` + a mock of
      `ContractReviewed = false`, a direct JSON-RPC invocation of
      `research_lab_destroy` (naming the tool by name, not via
      capability discovery) is refused with the same error kind as
      the reflective path refuses an equivalent call.
- [ ] A test proves that under `--access read` + `ContractReviewed = true`,
      the 10 read-only research tools still work and the 16 destructive
      ones are still refused.
- [ ] A test proves that `--access write` + `ContractReviewed = true`
      allows the destructive tools, exactly as it does today.

## Positive and negative controls

**Positive controls** (test that the gate still allows what it should):

1. `research_settings_get` under `--access read + ContractReviewed:true`
   succeeds.
2. `research_lab_destroy` under `--access write + ContractReviewed:true`
   succeeds (with a valid confirmation key).
3. `research_evidence_verify` under `--access read + ContractReviewed:true`
   succeeds.

**Negative controls** (test that the gate refuses what it should):

1. `research_lab_destroy` under `--access read + ContractReviewed:true`
   is refused with `Scope_Write`.
2. `research_settings_reset` under `--access read + ContractReviewed:true`
   is refused with `Scope_Write`.
3. Any destructive research tool under `--access write + ContractReviewed:false`
   is refused with `Policy_ReadOnlyBlocked` (because the gate treats
   unreviewed contract as an unmutable surface).
4. The reflective path's behavior is unchanged by R-16 (regression check).

## Regression test requirements

Tests added in R-16 go under
`src/ExHyperV.Mcp.Tests/Research/ResearchToolPolicyGateTests.cs`
(new file). They:

- Invoke each tool through the full MCP `InvokeAsync` path, not by
  calling the tool method directly. The wrapper must see the call.
- Use the `McpLaunchOptions` surface with explicit `Access`,
  `Loading`, `Toolsets` to pin the test scenario.
- Assert on error kind (the `L.Get(...)` localized key) and the
  actual Core method NOT being reached (via a service mock).

## Verification procedure

1. Run `src/ExHyperV.Mcp.Tests` to green.
2. Run the existing 11-failing Research tests; confirm R-16 did not
   change their count (the failures are pre-existing; R-16 is not
   authorized to touch them).
3. Launch MCP with `--doctor --access read --toolsets research --loading all`
   and `--access read --toolsets research --loading all` (interactive)
   and manually confirm:
   - 10 read-only research tools listed.
   - Each destructive tool refused by name under `--access read`
     with the policy error.
4. Launch MCP with the same options but
   `--access write`; confirm the destructive tools accept a valid
   confirmation key and refuse an invalid one (service-level check
   unchanged).

## Definition of done

- Acceptance criteria green.
- All positive and negative controls pass.
- Pre-existing MCP failures count unchanged (HANDOFF still records
  11, and R-16 does not claim to fix them).
- The commit message explains the symmetry: "reflective and
  dedicated MCP paths now consult the same policy gate before
  reaching Core; the gate is the single authorization boundary."
- `.scratch/research-workbench/remediation/README.md` updated with
  R-16's existence in the worklist.
- No weakening of any existing gate.

## Explicit non-scope

- R-16 does not touch the Core services. The gate change is in the
  MCP layer only.
- R-16 does not rename any `research_*` tool.
- R-16 does not change the confirmation-key policy (destroy,
  restore, deleteCheckpoint strings remain enforced at the service).
- R-16 does not add new `[McpServerTool]` attributes or new tools.
- R-16 is not an authorization-model overhaul; it closes a specific
  asymmetry between two existing paths.

## Status

**BACKLOG** since 2026-12-30 by user decision. Will move to READY when
its dependency (fingerprint resign + catalog classification) is
VERIFIED and before any ENOCH-federation work starts. Not currently
authorized to move to IMPLEMENTING.
