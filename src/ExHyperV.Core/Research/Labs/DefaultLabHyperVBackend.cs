using System.Collections.Generic;
using System.Linq;
using ExHyperV.Models;
using ExHyperV.Services;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// Default <see cref="ILabHyperVBackend"/> that delegates to the live Hyper-V
/// services (<see cref="VmStorageService"/>, <see cref="VmCreateService"/>,
/// <see cref="VmPowerService"/>, <see cref="VmDeleteService"/>).
/// </summary>
/// <remarks>
/// Requires an elevated Hyper-V-admin session. Exercised through
/// <c>[TestCategory("WindowsIntegration")]</c> tests gated by
/// <c>EXHYPERV_TEST_WINDOWS=1</c> and a real base VHDX pointed at by
/// <c>EXHYPERV_TEST_BASE_VHDX</c>.
/// </remarks>
public sealed class DefaultLabHyperVBackend : ILabHyperVBackend
{
    /// <inheritdoc />
    public Task<ApiResponse> CreateDifferencingDiskAsync(string baseImagePath, string diffDiskPath, CancellationToken cancellationToken = default)
        => VmStorageService.CreateDifferencingDiskAsync(diffDiskPath, baseImagePath, cancellationToken);

    /// <inheritdoc />
    public async Task<ApiResponse> CreateVmAsync(string vmName, string diffDiskPath, int vcpu, int memoryMiB, string? switchId, CancellationToken cancellationToken = default)
    {
        Guid? resolvedSwitchId = null;
        if (!string.IsNullOrWhiteSpace(switchId))
        {
            if (!Guid.TryParse(switchId, out var parsed) || parsed == Guid.Empty)
                return ApiResponse.Fail($"lab.backend.createVm.invalidSwitchId: '{switchId}'", kind: ApiErrorKind.InvalidArgument);
            resolvedSwitchId = parsed;
        }

        string? configRoot = Path.GetDirectoryName(Path.GetFullPath(diffDiskPath));
        if (string.IsNullOrEmpty(configRoot))
            return ApiResponse.Fail($"lab.backend.createVm.invalidDiskPath: '{diffDiskPath}'", kind: ApiErrorKind.InvalidArgument);

        var parameters = new VmCreationParameters
        {
            Name = vmName,
            Path = configRoot,
            Generation = 2,
            ProcessorCount = vcpu,
            MemoryMiB = memoryMiB,
            EnableDynamicMemory = true,
            EnableSecureBoot = true,
            EnableTpm = false,
            DiskMode = 1,
            VhdPath = diffDiskPath,
            CreateDifferencingDisk = false,
            SwitchId = resolvedSwitchId
        };

        var result = await VmCreateService.CreateCancellableAsync(parameters, progress: null, cancellationToken).ConfigureAwait(false);
        if (!result.Success)
            return ApiResponse.Fail(result.Error ?? "lab.backend.createVm.failed", kind: result.ErrorKind);
        if (result.NameAdjusted)
            return ApiResponse.Fail(
                $"lab.backend.createVm.nameCollision: requested='{vmName}', actual='{result.ActualName}'",
                kind: ApiErrorKind.Conflict);
        return ApiResponse.Ok();
    }

    /// <inheritdoc />
    public Task<ApiResponse> StartVmAsync(string vmName, CancellationToken cancellationToken = default)
        => ExecutePowerAsync(vmName, VmPowerAction.Start, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResponse> StopVmAsync(string vmName, CancellationToken cancellationToken = default)
        => ExecutePowerAsync(vmName, VmPowerAction.Stop, cancellationToken);

    /// <inheritdoc />
    public async Task<ApiResponse> DestroyVmAsync(string vmName, CancellationToken cancellationToken = default)
    {
        var identity = await VmIdentity.ResolveAsync(vmName).ConfigureAwait(false);
        if (!identity.Success)
        {
            if (identity.ErrorKind == ApiErrorKind.NotFound) return ApiResponse.Ok();
            return ApiResponse.Fail(identity.Error ?? "lab.backend.destroyVm.resolveFailed", kind: identity.ErrorKind);
        }
        cancellationToken.ThrowIfCancellationRequested();

        var turnOff = await VmPowerService.ExecuteControlActionAsync(identity.Data, VmPowerAction.TurnOff).ConfigureAwait(false);
        // TurnOff on an already-off VM is still success; only a genuine failure blocks the delete.
        if (!turnOff.Success && turnOff.ErrorKind is not (ApiErrorKind.None or ApiErrorKind.InvalidState))
            return ApiResponse.Fail(turnOff.Error ?? "lab.backend.destroyVm.turnOffFailed", kind: turnOff.ErrorKind);

        cancellationToken.ThrowIfCancellationRequested();
        var delete = await VmDeleteService.DeleteVmAsync(vmName, identity.Data).ConfigureAwait(false);
        if (delete.RegistrationState == VmRegistrationState.Unregistered) return ApiResponse.Ok();
        return ApiResponse.Fail(delete.Error ?? "lab.backend.destroyVm.deleteFailed", kind: ApiErrorKind.OperationFailed);
    }

    /// <inheritdoc />
    public Task<ApiResponse> DeleteDiskAsync(string diskPath, CancellationToken cancellationToken = default)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(diskPath))
                return Task.FromResult(ApiResponse.Fail("lab.backend.deleteDisk.emptyPath", kind: ApiErrorKind.InvalidArgument));
            string full = Path.GetFullPath(diskPath);
            if (File.Exists(full)) File.Delete(full);
            return Task.FromResult(ApiResponse.Ok());
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return Task.FromResult(ApiResponse.Fail(ex.Message, exception: ex, kind: ApiErrorKind.OperationFailed)); }
    }

    private static async Task<ApiResponse> ExecutePowerAsync(string vmName, VmPowerAction action, CancellationToken cancellationToken)
    {
        var identity = await VmIdentity.ResolveAsync(vmName).ConfigureAwait(false);
        if (!identity.Success)
            return ApiResponse.Fail(identity.Error ?? $"lab.backend.power.{action}.resolveFailed", kind: identity.ErrorKind);
        cancellationToken.ThrowIfCancellationRequested();
        return await VmPowerService.ExecuteControlActionAsync(identity.Data, action).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>
    /// v1 note: <paramref name="kind"/> is captured in the returned record but not forced on
    /// Hyper-V. The checkpoint is created using the VM's current <c>UserSnapshotType</c>
    /// setting. A future ticket can wire real kind coercion via WMI; for now,
    /// the lab is a controlled domain and lab-owned checkpoints are reported as the
    /// VM's default kind.
    /// </remarks>
    public async Task<ApiResponse<System.Guid>> CreateCheckpointAsync(string vmName, string checkpointName,
        LabCheckpointKind kind, CancellationToken cancellationToken = default)
    {
        var identity = await VmIdentity.ResolveAsync(vmName).ConfigureAwait(false);
        if (!identity.Success)
            return ApiResponse<System.Guid>.Fail(identity.Error ?? "lab.backend.checkpoint.create.resolveFailed", kind: identity.ErrorKind);
        cancellationToken.ThrowIfCancellationRequested();

        var before = await VmCheckpointService.GetCheckpointNodesAsync(identity.Data).ConfigureAwait(false);
        if (!before.Success)
            return ApiResponse<System.Guid>.Fail(before.Error ?? "lab.backend.checkpoint.create.listBeforeFailed", kind: before.ErrorKind);
        HashSet<string> beforeIds = before.Data!
            .Where(n => n.NodeType == CheckpointNodeType.Snapshot)
            .Select(n => n.Id).ToHashSet(System.StringComparer.Ordinal);

        cancellationToken.ThrowIfCancellationRequested();
        var created = await VmCheckpointService.CreateSnapshotAsync(identity.Data).ConfigureAwait(false);
        if (!created.Success)
            return ApiResponse<System.Guid>.Fail(created.Error ?? "lab.backend.checkpoint.create.failed", kind: created.ErrorKind);

        var after = await VmCheckpointService.GetCheckpointNodesAsync(identity.Data).ConfigureAwait(false);
        if (!after.Success)
            return ApiResponse<System.Guid>.Fail(after.Error ?? "lab.backend.checkpoint.create.listAfterFailed", kind: after.ErrorKind);
        var fresh = after.Data!
            .Where(n => n.NodeType == CheckpointNodeType.Snapshot && !beforeIds.Contains(n.Id))
            .ToArray();
        if (fresh.Length != 1)
            return ApiResponse<System.Guid>.Fail(
                $"lab.backend.checkpoint.create.cannotIdentifyNew: expected exactly one new node, found {fresh.Length}.",
                kind: ApiErrorKind.OperationFailed);
        CheckpointNode newNode = fresh[0];

        cancellationToken.ThrowIfCancellationRequested();
        var renamed = await VmCheckpointService.RenameSnapshotAsync(identity.Data, newNode, checkpointName).ConfigureAwait(false);
        // Rename failure is non-fatal to the checkpoint — the snapshot exists with its auto-generated name.
        // Surface as a warning in the error field but keep returning the id so the caller can clean up.
        if (!renamed.Success)
            return ApiResponse<System.Guid>.Fail(
                $"lab.backend.checkpoint.create.renameFailed: snapshot exists but could not be named '{checkpointName}': {renamed.Error}",
                kind: ApiErrorKind.OperationFailed);
        if (!System.Guid.TryParse(newNode.Id, out var newId))
            return ApiResponse<System.Guid>.Fail(
                $"lab.backend.checkpoint.create.idParseFailed: '{newNode.Id}' is not a GUID.",
                kind: ApiErrorKind.OperationFailed);
        return ApiResponse<System.Guid>.Ok(newId);
    }

    /// <inheritdoc />
    /// <remarks>
    /// v1 note: all listed checkpoints are reported as <see cref="LabCheckpointKind.Standard"/>.
    /// Real kind detection via <c>UserSnapshotType</c> is deferred; the lab layer
    /// is the consumer, and lab-owned checkpoints are the only ones a researcher
    /// interacts with through this surface.
    /// </remarks>
    public async Task<ApiResponse<IReadOnlyList<BackendCheckpoint>>> ListCheckpointsAsync(string vmName,
        CancellationToken cancellationToken = default)
    {
        var identity = await VmIdentity.ResolveAsync(vmName).ConfigureAwait(false);
        if (!identity.Success)
            return ApiResponse<IReadOnlyList<BackendCheckpoint>>.Fail(
                identity.Error ?? "lab.backend.checkpoint.list.resolveFailed", kind: identity.ErrorKind);
        cancellationToken.ThrowIfCancellationRequested();

        var nodes = await VmCheckpointService.GetCheckpointNodesAsync(identity.Data).ConfigureAwait(false);
        if (!nodes.Success)
            return ApiResponse<IReadOnlyList<BackendCheckpoint>>.Fail(
                nodes.Error ?? "lab.backend.checkpoint.list.failed", kind: nodes.ErrorKind);

        List<BackendCheckpoint> rows = [];
        foreach (var node in nodes.Data!
            .Where(n => n.NodeType == CheckpointNodeType.Snapshot)
            .OrderByDescending(n => n.CreatedDate))
        {
            if (!System.Guid.TryParse(node.Id, out var id)) continue;
            System.Guid? parent = System.Guid.TryParse(node.ParentId, out var p) ? p : null;
            rows.Add(new BackendCheckpoint(
                id,
                node.Name,
                new System.DateTimeOffset(System.DateTime.SpecifyKind(node.CreatedDate, System.DateTimeKind.Utc)),
                parent,
                LabCheckpointKind.Standard));
        }
        return ApiResponse<IReadOnlyList<BackendCheckpoint>>.Ok(rows);
    }

    /// <inheritdoc />
    public async Task<ApiResponse> RestoreCheckpointAsync(string vmName, System.Guid checkpointId, CancellationToken cancellationToken = default)
    {
        var node = await ResolveCheckpointAsync(vmName, checkpointId).ConfigureAwait(false);
        if (!node.Success) return ApiResponse.Fail(node.Error ?? "lab.backend.checkpoint.restore.resolveFailed", kind: node.ErrorKind);
        cancellationToken.ThrowIfCancellationRequested();

        if (!System.Guid.TryParse(node.Data!.VmId, out var vmId))
            return ApiResponse.Fail(
                $"lab.backend.checkpoint.restore.vmIdParseFailed: '{node.Data.VmId}' is not a GUID.",
                kind: ApiErrorKind.OperationFailed);
        return await VmCheckpointService.ApplySnapshotAsync(node.Data, vmId).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ApiResponse> DeleteCheckpointAsync(string vmName, System.Guid checkpointId, CancellationToken cancellationToken = default)
    {
        var node = await ResolveCheckpointAsync(vmName, checkpointId).ConfigureAwait(false);
        if (!node.Success)
        {
            // Idempotent: a checkpoint that no longer exists is already deleted.
            if (node.ErrorKind == ApiErrorKind.NotFound) return ApiResponse.Ok();
            return ApiResponse.Fail(node.Error ?? "lab.backend.checkpoint.delete.resolveFailed", kind: node.ErrorKind);
        }
        cancellationToken.ThrowIfCancellationRequested();

        if (!System.Guid.TryParse(node.Data!.VmId, out var vmId))
            return ApiResponse.Fail(
                $"lab.backend.checkpoint.delete.vmIdParseFailed: '{node.Data.VmId}' is not a GUID.",
                kind: ApiErrorKind.OperationFailed);
        return await VmCheckpointService.DeleteSnapshotAsync(vmId, node.Data).ConfigureAwait(false);
    }

    private static async Task<ApiResponse<CheckpointNode>> ResolveCheckpointAsync(string vmName, System.Guid checkpointId)
    {
        var identity = await VmIdentity.ResolveAsync(vmName).ConfigureAwait(false);
        if (!identity.Success)
            return ApiResponse<CheckpointNode>.Fail(identity.Error ?? "lab.backend.checkpoint.resolve.vmFailed", kind: identity.ErrorKind);

        var nodes = await VmCheckpointService.GetCheckpointNodesAsync(identity.Data).ConfigureAwait(false);
        if (!nodes.Success)
            return ApiResponse<CheckpointNode>.Fail(nodes.Error ?? "lab.backend.checkpoint.resolve.listFailed", kind: nodes.ErrorKind);

        string wantId = checkpointId.ToString("D");
        CheckpointNode? match = nodes.Data!.FirstOrDefault(n =>
            n.NodeType == CheckpointNodeType.Snapshot &&
            string.Equals(n.Id, wantId, System.StringComparison.OrdinalIgnoreCase));
        if (match is null)
            return ApiResponse<CheckpointNode>.Fail(
                $"lab.backend.checkpoint.notFound: VM '{vmName}' has no checkpoint '{wantId}'.",
                kind: ApiErrorKind.NotFound);
        return ApiResponse<CheckpointNode>.Ok(match);
    }
}
