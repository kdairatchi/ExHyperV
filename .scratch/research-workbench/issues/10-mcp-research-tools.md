# 10 — MCP research tools (T11)

Status: in-progress — remains open until T10d qualified (implemented+qualified: research_settings_*, research_profile_*, research_lab_*, research_run_*; T10d: research_evidence_finalize + verify; T12: manual handoff)
Type: task
Slice: 1b
Original ID: T11
Blocked by: 05, 06, 07, 08, 09
Size: M

## Outcome

Expose research services through MCP tools, following the existing
`[McpServerToolType]` + `[McpServerTool(Name = "research_...", ...)]` +
`[CoreBinding(typeof(X), nameof(Y), ...)]` pattern from `VmTools.cs`.

## Files to touch

New under `src/ExHyperV.Mcp/Tools/`:

- `ResearchTools.cs` — one class with all 13 handlers (see list below).
- Optionally split into `ResearchProfileTools.cs`, `ResearchLabTools.cs`,
  `ResearchRunTools.cs`, `ResearchEvidenceTools.cs` if the class grows
  past ~400 lines. Prefer one file first.

Update `src/ExHyperV.Mcp/Hosting/`:

- `CoreResources.cs` — register `IResearchProfileStore`,
  `IResearchLabService`, `IResearchRunService`, `IEvidenceStore`,
  `ITaxonomyCatalog` in DI.
- `ToolRegistry.cs` — no change expected; attribute discovery picks up
  the new type.

Tests at `src/ExHyperV.Mcp.Tests/Research/`:

- `ResearchToolsRegistrationTests.cs` — the 13 tool names appear in the
  launched surface; `CoreBinding` targets resolve.
- `ResearchToolsContractTests.cs` — a smoke call per tool on fakes.

## Handlers (13)

| Tool name | Core binding | Read-only |
|---|---|---|
| `research_profile_list` | `IResearchProfileStore.List` | true |
| `research_profile_get` | `IResearchProfileStore.Get` | true |
| `research_profile_validate` | `IResearchProfileStore.Validate` | true |
| `research_plan` | `IResearchLabService.Plan` | true |
| `research_lab_create` | `IResearchLabService.CreateAsync` | false |
| `research_lab_status` | `IResearchLabService.GetStatusAsync` | true |
| `research_lab_reset` | `IResearchLabService.ResetAsync` | false |
| `research_run_start` | `IResearchRunService.StartAsync` | false |
| `research_run_status` | `IResearchRunService.GetStatusAsync` | true |
| `research_evidence_collect` | `IEvidenceStore.CollectAsync` | false |
| `research_evidence_verify` | `IEvidenceStore.VerifyAsync` | true |
| `research_taxonomy_search` | `ITaxonomyCatalog.Search` | true |
| `research_scope_record` | `IResearchRunService.RecordScopeAsync` | false |

## Test expectations

- Every handler returns `CallToolResult` via `ToolReply.Result(...)` or
  `ToolReply.Error(...)` (same helpers `VmTools` uses).
- Non-read-only tools go through `VmScopeGuard` when they target a specific
  VM. Decide if research gets its own guard or reuses `VmScopeGuard`
  (see Fog note in `map.md`).
- `research_lab_create` requires a confirmation token returned by
  `research_plan`; token mismatch → `ToolReply.Error` with
  `Code = "research.confirmation.stale"`.

## Notes

- `L.Get`/`L.Format` localization: add new resource keys matching the
  existing zh/en symmetry rule (`AppStructureTests` checks resx but Mcp
  localization is separate — still, keep both zh and en keys in sync).
- Do not introduce guest-side execution MCP tools in this ticket. T12
  covers the manual-handoff descriptors.
