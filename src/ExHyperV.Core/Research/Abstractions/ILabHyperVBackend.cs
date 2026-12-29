using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// Narrow Hyper-V surface the <see cref="IResearchLabService"/> depends on.
/// </summary>
/// <remarks>
/// Deliberately scoped to the six operations T06 needs; decouples the lab
/// service from the full <c>ExHyperV.Services.VmCreateService</c> API so
/// tests can run without Hyper-V. Production wiring lands in T06b: a default
/// implementation that delegates to <c>VmCreateService</c> + related services.
/// </remarks>
public interface ILabHyperVBackend
{
    /// <summary>Create a VHDX differencing disk at <paramref name="diffDiskPath"/> with <paramref name="baseImagePath"/> as its read-only parent.</summary>
    Task<ApiResponse> CreateDifferencingDiskAsync(string baseImagePath, string diffDiskPath, CancellationToken cancellationToken = default);

    /// <summary>Create (not start) a VM wired to <paramref name="diffDiskPath"/>. <paramref name="switchId"/> is null for offline labs.</summary>
    Task<ApiResponse> CreateVmAsync(string vmName, string diffDiskPath, int vcpu, int memoryMiB, string? switchId, CancellationToken cancellationToken = default);

    /// <summary>Start the VM named <paramref name="vmName"/>.</summary>
    Task<ApiResponse> StartVmAsync(string vmName, CancellationToken cancellationToken = default);

    /// <summary>Stop the VM named <paramref name="vmName"/>.</summary>
    Task<ApiResponse> StopVmAsync(string vmName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Destroy the VM named <paramref name="vmName"/>. Must be idempotent:
    /// calling for a VM that no longer exists returns success.
    /// </summary>
    Task<ApiResponse> DestroyVmAsync(string vmName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Delete the disk file at <paramref name="diskPath"/>. Must be idempotent
    /// for an absent file. Must not touch the base image.
    /// </summary>
    Task<ApiResponse> DeleteDiskAsync(string diskPath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Create a Hyper-V checkpoint of <paramref name="vmName"/>, labeled
    /// <paramref name="checkpointName"/>, capturing the state named by
    /// <paramref name="kind"/>. Returns Hyper-V's new <c>ConfigurationID</c>.
    /// </summary>
    Task<ApiResponse<System.Guid>> CreateCheckpointAsync(string vmName, string checkpointName,
        LabCheckpointKind kind, CancellationToken cancellationToken = default);

    /// <summary>
    /// List every checkpoint attached to <paramref name="vmName"/>, most recent first.
    /// Logical nodes (origin / current) are excluded.
    /// </summary>
    Task<ApiResponse<System.Collections.Generic.IReadOnlyList<BackendCheckpoint>>> ListCheckpointsAsync(string vmName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Restore the VM to the checkpoint with <paramref name="checkpointId"/>.
    /// Hyper-V leaves sibling and descendant checkpoints on disk.
    /// </summary>
    Task<ApiResponse> RestoreCheckpointAsync(string vmName, System.Guid checkpointId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Delete the checkpoint with <paramref name="checkpointId"/>. Hyper-V merges
    /// its disk chain in the background; backend returns only after the merge completes.
    /// </summary>
    Task<ApiResponse> DeleteCheckpointAsync(string vmName, System.Guid checkpointId,
        CancellationToken cancellationToken = default);
}
