using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// Lab lifecycle: plan, create (provision), start, stop, destroy.
/// Persists each change to <c>&lt;Paths.Workspaces&gt;/&lt;labId&gt;/lab.json</c>.
/// </summary>
/// <remarks>
/// <para>
/// One lab, many runs. The lab is the long-lived environment; <see cref="Run"/>
/// (T05) is one attempt against it.
/// </para>
/// <para>
/// Safety invariant (fail-closed): a profile whose <c>isolation.mode == "networked"</c>
/// cannot be created until the scope-record ticket lands. <c>CreateAsync</c>
/// returns <c>lab.scope.notImplemented</c> for networked profiles.
/// </para>
/// </remarks>
public interface IResearchLabService
{
    /// <summary>Record a lab plan; VM is not yet provisioned.</summary>
    Task<ApiResponse<Lab>> PlanAsync(ResolvedProfile resolved, string baseImagePath, string? displayName = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Provision the VM and differencing disk. On partial failure, clean up
    /// what was created and transition to <see cref="LabState.Errored"/>.
    /// Refuses networked profiles until the scope ticket lands.
    /// </summary>
    Task<ApiResponse<Lab>> CreateAsync(string labId, CancellationToken cancellationToken = default);

    /// <summary>Start the VM. Valid from <see cref="LabState.Provisioned"/> or <see cref="LabState.Stopped"/>.</summary>
    Task<ApiResponse<Lab>> StartAsync(string labId, CancellationToken cancellationToken = default);

    /// <summary>Stop the VM. Valid from <see cref="LabState.Running"/>.</summary>
    Task<ApiResponse<Lab>> StopAsync(string labId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Delete the VM, differencing disk, and workspace folder. Idempotent —
    /// a second call succeeds. Requires a <see cref="LabConfirmation"/> with
    /// <c>Key == "destroy"</c>. Leaves the base image untouched.
    /// </summary>
    Task<ApiResponse<Lab>> DestroyAsync(string labId, LabConfirmation confirmation, CancellationToken cancellationToken = default);

    /// <summary>Load a lab by id.</summary>
    Task<ApiResponse<Lab>> GetAsync(string labId, CancellationToken cancellationToken = default);

    /// <summary>List every lab id with a readable manifest under the workspaces root.</summary>
    IReadOnlyList<string> ListIds();

    /// <summary>
    /// Create a Hyper-V checkpoint on the lab's VM, labeled <paramref name="name"/>,
    /// capturing memory + disk (<see cref="LabCheckpointKind.Standard"/>) by default.
    /// Enforces <c>LimitPolicy.MaxCheckpointsPerLab</c> before calling the backend.
    /// </summary>
    Task<ApiResponse<LabCheckpoint>> CreateCheckpointAsync(string labId, string name,
        LabCheckpointKind kind = LabCheckpointKind.Standard, CancellationToken cancellationToken = default);

    /// <summary>List the lab's checkpoints live from the backend.</summary>
    Task<ApiResponse<IReadOnlyList<LabCheckpoint>>> ListCheckpointsAsync(string labId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Restore the lab's VM to checkpoint <paramref name="checkpointId"/>. Requires a
    /// <see cref="LabConfirmation"/> with <c>Key == "restore"</c>. Current VM state
    /// is replaced by the captured state; sibling checkpoints stay on disk.
    /// </summary>
    Task<ApiResponse<Lab>> RestoreCheckpointAsync(string labId, Guid checkpointId,
        LabConfirmation confirmation, CancellationToken cancellationToken = default);

    /// <summary>
    /// Delete checkpoint <paramref name="checkpointId"/>. Requires a
    /// <see cref="LabConfirmation"/> with <c>Key == "deleteCheckpoint"</c>. Hyper-V
    /// auto-merges the diff chain; the backend returns only after the merge completes.
    /// </summary>
    Task<ApiResponse> DeleteCheckpointAsync(string labId, Guid checkpointId,
        LabConfirmation confirmation, CancellationToken cancellationToken = default);
}
