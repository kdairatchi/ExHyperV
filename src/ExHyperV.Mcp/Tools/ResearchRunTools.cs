using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Mcp.Hosting;
using ExHyperV.Research;
using ExHyperV.Tools;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace ExHyperV.Mcp.Tools;

/// <summary>
/// MCP surface for the research workbench's run lifecycle — plan, confirm,
/// acknowledge warnings, start, execute, get, list, cancel.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Execute"/> resolves the profile server-side from the run's
/// recorded <c>ProfileId</c>. Callers cannot substitute a different profile
/// at execution time: even if they could, the runner compares the resolved
/// profile's canonical SHA-256 against the one captured at plan time and
/// refuses on mismatch.
/// </para>
/// <para>
/// The run service is the single gate for confirmation enforcement. Execute
/// does not short-circuit it: when a run is still <c>Planned</c>, Execute
/// delegates to <c>StartAsync</c>, which refuses while any required
/// confirmation or warning acknowledgement is missing. Concurrent execute
/// attempts on the same run are refused in the runner before any adapter
/// is invoked.
/// </para>
/// </remarks>
[McpServerToolType]
public sealed class ResearchRunTools(
    IResearchRunService runService,
    IResearchAdapterRunner runner,
    ProfileResolver resolver,
    ResearchSettings settings)
{
    [CoreBinding(typeof(IResearchRunService), nameof(IResearchRunService.PlanAsync), typeof(ResolvedProfile), typeof(string), typeof(IReadOnlyList<ProfileValidationFinding>), typeof(CancellationToken))]
    [McpServerTool(Name = "research_run_plan", Title = "Plan Research Run", Destructive = false, OpenWorld = false)]
    [Description("Create a Planned run bound to the resolved profile and the intended lab. The server re-resolves the profile from its id so the run captures a canonical profile snapshot that execute will later verify.")]
    public Task<CallToolResult> Plan(
        [Description("Profile id to resolve server-side, e.g. 'windows-binary-triage'.")] string profileId,
        [Description("Lab id the run is bound to.")] string labId,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
    {
        ApiResponse<ResolvedResearchPath> lab = ResearchIdentity.ResolveLab(settings, labId);
        if (!lab.Success || lab.Data is null)
            return ToolReply.From(ApiResponse<Run>.Fail(lab.Error!, kind: lab.ErrorKind, exception: lab.Exception));
        ApiResponse<ResolvedProfile> resolved = await resolver.ResolveAsync(profileId, cancellationToken);
        if (!resolved.Success || resolved.Data is null)
            return ToolReply.From(ApiResponse<Run>.Fail(resolved.Error!, kind: resolved.ErrorKind));
        return ToolReply.From(await runService.PlanAsync(resolved.Data, lab.Data.CanonicalId, findings: null, cancellationToken));
    });

    [CoreBinding(typeof(IResearchRunService), nameof(IResearchRunService.AddConfirmationAsync), typeof(string), typeof(string), typeof(string), typeof(CancellationToken))]
    [McpServerTool(Name = "research_run_ack_confirmation", Title = "Acknowledge Run Confirmation", Destructive = false, OpenWorld = false)]
    [Description("Persist a researcher acknowledgement for a profile-declared confirmation key. Idempotent — a second ack with the same key replaces the earlier timestamp.")]
    public Task<CallToolResult> AckConfirmation(
        [Description("Run id.")] string runId,
        [Description("Confirmation key declared by the profile.")] string key,
        [Description("Optional identity of the researcher who acknowledged.")] string? acknowledgedBy = null,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await runService.AddConfirmationAsync(runId, key, acknowledgedBy, cancellationToken)));

    [CoreBinding(typeof(IResearchRunService), nameof(IResearchRunService.AcknowledgeWarningAsync), typeof(string), typeof(string), typeof(string), typeof(string), typeof(CancellationToken))]
    [McpServerTool(Name = "research_run_ack_warning", Title = "Acknowledge Run Warning", Destructive = false, OpenWorld = false)]
    [Description("Persist a researcher acknowledgement for a Warning-severity finding. Reason is required so the audit trail records why the researcher chose to proceed.")]
    public Task<CallToolResult> AckWarning(
        [Description("Run id.")] string runId,
        [Description("Dotted finding code, e.g. 'profile.resources.memory.tight'.")] string code,
        [Description("Human-readable reason for proceeding despite the warning.")] string reason,
        [Description("Optional identity of the researcher.")] string? acknowledgedBy = null,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await runService.AcknowledgeWarningAsync(runId, code, reason, acknowledgedBy, cancellationToken)));

    [CoreBinding(typeof(IResearchRunService), nameof(IResearchRunService.StartAsync), typeof(string), typeof(CancellationToken))]
    [McpServerTool(Name = "research_run_start", Title = "Start Research Run", Destructive = false, OpenWorld = false)]
    [Description("Transition the run from Planned to Running. Refuses while any required confirmation or warning acknowledgement is still missing. Does not invoke adapters.")]
    public Task<CallToolResult> Start(
        [Description("Run id.")] string runId,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await runService.StartAsync(runId, cancellationToken)));

    [CoreBinding(typeof(IResearchAdapterRunner), nameof(IResearchAdapterRunner.ExecuteAsync), typeof(string), typeof(ResolvedProfile), typeof(AdapterInput), typeof(string), typeof(CancellationToken))]
    [McpServerTool(Name = "research_run_execute", Title = "Execute Research Run", Destructive = true, OpenWorld = false)]
    [Description("Invoke adapters against the run's profile. The server resolves the profile from the run's recorded ProfileId and derives the bundle path from configured settings — callers cannot substitute either. If the run is Planned, Execute will also run the Start gate (enforces confirmations); a terminal or already-executing run is refused before any adapter runs.")]
    public Task<CallToolResult> Execute(
        [Description("Run id.")] string runId,
        [Description("Absolute path to the primary target file or directory for the adapter.")] string targetPath,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
    {
        // Route the caller-supplied runId through the canonical resolver
        // instead of recomputing the bundle path here — defence in depth
        // beyond runService.GetAsync's own guard.
        ApiResponse<ResolvedResearchPath> resolvedRun = ResearchIdentity.ResolveRun(settings, runId);
        if (!resolvedRun.Success || resolvedRun.Data is null)
            return ToolReply.From(ApiResponse<ResearchRunCompletion>.Fail(
                resolvedRun.Error!, kind: resolvedRun.ErrorKind, exception: resolvedRun.Exception));
        string canonicalRunId = resolvedRun.Data.CanonicalId;

        ApiResponse<Run> loaded = await runService.GetAsync(canonicalRunId, cancellationToken);
        if (!loaded.Success || loaded.Data is null)
            return ToolReply.From(ApiResponse<ResearchRunCompletion>.Fail(loaded.Error!, kind: loaded.ErrorKind));

        // Server-side profile resolution: trust only the run's recorded ProfileId.
        ApiResponse<ResolvedProfile> resolved = await resolver.ResolveAsync(loaded.Data.ProfileId, cancellationToken);
        if (!resolved.Success || resolved.Data is null)
            return ToolReply.From(ApiResponse<ResearchRunCompletion>.Fail(resolved.Error!, kind: resolved.ErrorKind));

        AdapterInput primary = new(targetPath, new Dictionary<string, string>());
        return ToolReply.From(await runner.ExecuteAsync(canonicalRunId, resolved.Data, primary, resolvedRun.Data.OwnedFolder, cancellationToken));
    });

    [CoreBinding(typeof(IResearchRunService), nameof(IResearchRunService.GetAsync), typeof(string), typeof(CancellationToken))]
    [McpServerTool(Name = "research_run_get", Title = "Get Research Run", ReadOnly = true, OpenWorld = false)]
    [Description("Load the run manifest by id.")]
    public Task<CallToolResult> Get(
        [Description("Run id.")] string runId,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await runService.GetAsync(runId, cancellationToken)));

    [CoreBinding(typeof(IResearchRunService), nameof(IResearchRunService.ListRunIds))]
    [McpServerTool(Name = "research_run_list", Title = "List Research Runs", ReadOnly = true, OpenWorld = false)]
    [Description("List every run id that has a readable manifest under the configured evidence root.")]
    public Task<CallToolResult> List(CancellationToken cancellationToken = default) => ToolReply.Run(() =>
    {
        IReadOnlyList<string> ids = runService.ListRunIds();
        return Task.FromResult(ToolReply.From(ApiResponse<IReadOnlyList<string>>.Ok(ids)));
    });

    [CoreBinding(typeof(IResearchRunService), nameof(IResearchRunService.CancelAsync), typeof(string), typeof(string), typeof(CancellationToken))]
    [McpServerTool(Name = "research_run_cancel", Title = "Cancel Research Run", Destructive = true, OpenWorld = false)]
    [Description("Transition any non-terminal run to Cancelled. Reason is persisted as the terminal reason.")]
    public Task<CallToolResult> Cancel(
        [Description("Run id.")] string runId,
        [Description("Optional reason for cancellation; persisted in the run manifest.")] string? reason = null,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await runService.CancelAsync(runId, reason, cancellationToken)));
}
