using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Mcp.Hosting;
using ExHyperV.Research;
using ExHyperV.Tools;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace ExHyperV.Mcp.Tools;

/// <summary>
/// MCP surface for the research workbench's lab lifecycle — plan, create,
/// start, stop, destroy a disposable Hyper-V lab, plus checkpoint CRUD.
/// </summary>
/// <remarks>
/// Confirmation-gated operations (destroy, checkpoint restore, checkpoint
/// delete) take a <c>confirmationKey</c> argument and forward it verbatim
/// as a <see cref="LabConfirmation"/>. The Core service is the single source
/// of truth for key validation; this tool does not pre-screen keys. A wrong
/// or missing key is rejected by the service before the Hyper-V backend is
/// touched (see <c>ResearchLabServiceTests</c>). The run-level <c>start</c>
/// confirmation declared in a profile's <c>confirmations</c> list is enforced
/// in the run surface, not here — lab-level start is a mechanical
/// Provisioned|Stopped → Running transition.
/// </remarks>
[McpServerToolType]
public sealed class ResearchLabTools(IResearchLabService service, ProfileResolver resolver)
{
    [CoreBinding(typeof(IResearchLabService), nameof(IResearchLabService.PlanAsync), typeof(ResolvedProfile), typeof(string), typeof(string), typeof(CancellationToken))]
    [McpServerTool(Name = "research_lab_plan", Title = "Plan Research Lab", Destructive = false, OpenWorld = false)]
    [Description("Resolve a profile by ID and record a lab plan against it. No VM is provisioned yet; use research_lab_create to provision.")]
    public Task<CallToolResult> Plan(
        [Description("Profile id to resolve, e.g. 'windows-binary-triage'.")] string profileId,
        [Description("Absolute path to the researcher's base VHDX image.")] string baseImagePath,
        [Description("Optional display name for the lab; defaults to the profile name.")] string? displayName = null,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
    {
        ApiResponse<ResolvedProfile> resolved = await resolver.ResolveAsync(profileId, cancellationToken);
        if (!resolved.Success || resolved.Data is null)
            return ToolReply.From(ApiResponse<Lab>.Fail(resolved.Error!, kind: resolved.ErrorKind));
        return ToolReply.From(await service.PlanAsync(resolved.Data, baseImagePath, displayName, cancellationToken));
    });

    [CoreBinding(typeof(IResearchLabService), nameof(IResearchLabService.CreateAsync), typeof(string), typeof(CancellationToken))]
    [McpServerTool(Name = "research_lab_create", Title = "Create Research Lab", Destructive = false, OpenWorld = false)]
    [Description("Provision the lab's VM and differencing disk. Idempotent only on successful completion; a failed create cleans up what it created.")]
    public Task<CallToolResult> Create(
        [Description("Lab id returned by research_lab_plan.")] string labId,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await service.CreateAsync(labId, cancellationToken)));

    [CoreBinding(typeof(IResearchLabService), nameof(IResearchLabService.StartAsync), typeof(string), typeof(CancellationToken))]
    [McpServerTool(Name = "research_lab_start", Title = "Start Research Lab VM", Destructive = false, OpenWorld = false)]
    [Description("Start the lab's VM. Valid from Provisioned or Stopped. No confirmation required — lab-level start is a mechanical state transition.")]
    public Task<CallToolResult> Start(
        [Description("Lab id.")] string labId,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await service.StartAsync(labId, cancellationToken)));

    [CoreBinding(typeof(IResearchLabService), nameof(IResearchLabService.StopAsync), typeof(string), typeof(CancellationToken))]
    [McpServerTool(Name = "research_lab_stop", Title = "Stop Research Lab VM", Destructive = false, OpenWorld = false)]
    [Description("Stop the lab's VM. Valid from Running.")]
    public Task<CallToolResult> Stop(
        [Description("Lab id.")] string labId,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await service.StopAsync(labId, cancellationToken)));

    [CoreBinding(typeof(IResearchLabService), nameof(IResearchLabService.DestroyAsync), typeof(string), typeof(LabConfirmation), typeof(CancellationToken))]
    [McpServerTool(Name = "research_lab_destroy", Title = "Destroy Research Lab", Destructive = true, OpenWorld = false)]
    [Description("Delete the lab's VM, differencing disk, and workspace folder. Requires confirmationKey='destroy'. Base image is never touched.")]
    public Task<CallToolResult> Destroy(
        [Description("Lab id.")] string labId,
        [Description("Must be 'destroy'; any other value is rejected by the service before the backend is touched.")] string confirmationKey,
        [Description("Optional identity of the researcher who acknowledged. Not authenticated in v0.1.")] string? acknowledgedBy = null,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
    {
        LabConfirmation confirmation = new(confirmationKey, DateTime.UtcNow, acknowledgedBy);
        return ToolReply.From(await service.DestroyAsync(labId, confirmation, cancellationToken));
    });

    [CoreBinding(typeof(IResearchLabService), nameof(IResearchLabService.GetAsync), typeof(string), typeof(CancellationToken))]
    [McpServerTool(Name = "research_lab_get", Title = "Get Research Lab", ReadOnly = true, OpenWorld = false)]
    [Description("Load a lab manifest by id.")]
    public Task<CallToolResult> Get(
        [Description("Lab id.")] string labId,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await service.GetAsync(labId, cancellationToken)));

    [CoreBinding(typeof(IResearchLabService), nameof(IResearchLabService.ListIds))]
    [McpServerTool(Name = "research_lab_list", Title = "List Research Labs", ReadOnly = true, OpenWorld = false)]
    [Description("List the IDs of every lab with a readable manifest under the workspaces root.")]
    public Task<CallToolResult> List(CancellationToken cancellationToken = default) => ToolReply.Run(() =>
    {
        System.Collections.Generic.IReadOnlyList<string> ids = service.ListIds();
        return Task.FromResult(ToolReply.From(ApiResponse<System.Collections.Generic.IReadOnlyList<string>>.Ok(ids)));
    });

    [CoreBinding(typeof(IResearchLabService), nameof(IResearchLabService.CreateCheckpointAsync), typeof(string), typeof(string), typeof(LabCheckpointKind), typeof(CancellationToken))]
    [McpServerTool(Name = "research_lab_checkpoint_create", Title = "Create Lab Checkpoint", Destructive = false, OpenWorld = false)]
    [Description("Create a Hyper-V checkpoint on the lab's VM. Enforces LimitPolicy.MaxCheckpointsPerLab before calling the backend.")]
    public Task<CallToolResult> CheckpointCreate(
        [Description("Lab id.")] string labId,
        [Description("Human-readable checkpoint name, e.g. 'pre-exploit'.")] string name,
        [Description("Checkpoint kind. Standard (default) captures config, memory and disk. Production is VSS-consistent disk-only.")] LabCheckpointKind kind = LabCheckpointKind.Standard,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await service.CreateCheckpointAsync(labId, name, kind, cancellationToken)));

    [CoreBinding(typeof(IResearchLabService), nameof(IResearchLabService.ListCheckpointsAsync), typeof(string), typeof(CancellationToken))]
    [McpServerTool(Name = "research_lab_checkpoint_list", Title = "List Lab Checkpoints", ReadOnly = true, OpenWorld = false)]
    [Description("List the lab's checkpoints live from the backend.")]
    public Task<CallToolResult> CheckpointList(
        [Description("Lab id.")] string labId,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await service.ListCheckpointsAsync(labId, cancellationToken)));

    [CoreBinding(typeof(IResearchLabService), nameof(IResearchLabService.RestoreCheckpointAsync), typeof(string), typeof(Guid), typeof(LabConfirmation), typeof(CancellationToken))]
    [McpServerTool(Name = "research_lab_checkpoint_restore", Title = "Restore Lab Checkpoint", Destructive = true, OpenWorld = false)]
    [Description("Restore the lab's VM to a checkpoint. Requires confirmationKey='restore'. Replaces current VM state; sibling checkpoints stay on disk.")]
    public Task<CallToolResult> CheckpointRestore(
        [Description("Lab id.")] string labId,
        [Description("Checkpoint id (GUID).")] Guid checkpointId,
        [Description("Must be 'restore'; any other value is rejected by the service before the backend is touched.")] string confirmationKey,
        [Description("Optional identity of the researcher who acknowledged.")] string? acknowledgedBy = null,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
    {
        LabConfirmation confirmation = new(confirmationKey, DateTime.UtcNow, acknowledgedBy);
        return ToolReply.From(await service.RestoreCheckpointAsync(labId, checkpointId, confirmation, cancellationToken));
    });

    [CoreBinding(typeof(IResearchLabService), nameof(IResearchLabService.DeleteCheckpointAsync), typeof(string), typeof(Guid), typeof(LabConfirmation), typeof(CancellationToken))]
    [McpServerTool(Name = "research_lab_checkpoint_delete", Title = "Delete Lab Checkpoint", Destructive = true, OpenWorld = false)]
    [Description("Delete a checkpoint. Requires confirmationKey='deleteCheckpoint'. Hyper-V auto-merges the diff chain; returns only after merge completes.")]
    public Task<CallToolResult> CheckpointDelete(
        [Description("Lab id.")] string labId,
        [Description("Checkpoint id (GUID).")] Guid checkpointId,
        [Description("Must be 'deleteCheckpoint'; any other value is rejected by the service before the backend is touched.")] string confirmationKey,
        [Description("Optional identity of the researcher who acknowledged.")] string? acknowledgedBy = null,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
    {
        LabConfirmation confirmation = new(confirmationKey, DateTime.UtcNow, acknowledgedBy);
        return ToolReply.From(await service.DeleteCheckpointAsync(labId, checkpointId, confirmation, cancellationToken));
    });
}
