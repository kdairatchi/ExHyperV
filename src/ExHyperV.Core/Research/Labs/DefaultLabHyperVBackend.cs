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
    private readonly Func<Guid, Task<ApiResponse<string>>> readVmHome;

    /// <summary>Creates a backend for the local Hyper-V host.</summary>
    public DefaultLabHyperVBackend() : this(ReadVmHomeAsync) { }

    internal DefaultLabHyperVBackend(Func<Guid, Task<ApiResponse<string>>> readVmHome)
        => this.readVmHome = readVmHome;

    /// <inheritdoc />
    public Task<ApiResponse> CreateDifferencingDiskAsync(string baseImagePath, string diffDiskPath, CancellationToken cancellationToken = default)
        => VmStorageService.CreateDifferencingDiskAsync(diffDiskPath, baseImagePath, cancellationToken);

    /// <inheritdoc />
    public async Task<ApiResponse<LabResourceBinding>> CreateVmAsync(string vmName, string diffDiskPath, int vcpu, int memoryMiB, string? switchId, CancellationToken cancellationToken = default)
    {
        Guid? resolvedSwitchId = null;
        if (!string.IsNullOrWhiteSpace(switchId))
        {
            if (!Guid.TryParse(switchId, out var parsed) || parsed == Guid.Empty)
                return ApiResponse<LabResourceBinding>.Fail($"lab.backend.createVm.invalidSwitchId: '{switchId}'", kind: ApiErrorKind.InvalidArgument);
            resolvedSwitchId = parsed;
        }

        string? configRoot = Path.GetDirectoryName(Path.GetFullPath(diffDiskPath));
        if (string.IsNullOrEmpty(configRoot))
            return ApiResponse<LabResourceBinding>.Fail($"lab.backend.createVm.invalidDiskPath: '{diffDiskPath}'", kind: ApiErrorKind.InvalidArgument);

        string diskIdentity;
        try
        {
            ResearchPathProbe.Inspect(ResearchPathProbe.Instance, Path.GetFullPath(diffDiskPath));
            diskIdentity = HostDiskResource.Image(diffDiskPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return ApiResponse<LabResourceBinding>.Fail("lab.resource.diskIdentityUnavailable: could not bind the differencing disk.",
                kind: ApiErrorKind.AccessDenied, exception: ex);
        }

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
            return ApiResponse<LabResourceBinding>.Fail(result.Error ?? "lab.backend.createVm.failed", kind: result.ErrorKind);
        if (result.NameAdjusted)
        {
            if (result.VmId is not Guid adjustedId ||
                (await VmDeleteService.DestroyVmAsync(result.ActualName ?? vmName, adjustedId).ConfigureAwait(false))
                    .RegistrationState != VmRegistrationState.Unregistered)
                return ApiResponse<LabResourceBinding>.Fail("lab.backend.createVm.rollbackUnknown: check the VM registration before cleanup.",
                    kind: ApiErrorKind.OutcomeUnknown);
            return ApiResponse<LabResourceBinding>.Fail(
                $"lab.backend.createVm.nameCollision: requested='{vmName}', actual='{result.ActualName}'",
                kind: ApiErrorKind.Conflict);
        }
        return result.VmId is Guid vmId && vmId != Guid.Empty
            ? ApiResponse<LabResourceBinding>.Ok(new(vmId, diskIdentity))
            : ApiResponse<LabResourceBinding>.Fail("lab.resource.vmIdentityUnavailable: provisioning did not return a VM identity.",
                kind: ApiErrorKind.OutcomeUnknown);
    }

    /// <inheritdoc />
    public async Task<ApiResponse> VerifyOwnershipAsync(Lab lab, bool allowMissing, CancellationToken cancellationToken = default)
    {
        if (lab.Resources is not { } binding || binding.VmId == Guid.Empty || string.IsNullOrWhiteSpace(binding.DiskIdentity))
            return OwnershipMismatch(lab.LabId);

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var disk = ResearchPathProbe.Inspect(ResearchPathProbe.Instance, lab.DifferencingDiskPath);
            if (disk is null ? !allowMissing :
                (disk.Value & FileAttributes.Directory) != 0 ||
                !string.Equals(HostDiskResource.Image(lab.DifferencingDiskPath), binding.DiskIdentity, StringComparison.Ordinal))
                return OwnershipMismatch(lab.LabId);

            string workspace = Path.GetDirectoryName(lab.DifferencingDiskPath)!;
            string expectedHome = Path.Combine(workspace, lab.VmName);
            var home = await readVmHome(binding.VmId).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!home.Success && home.ErrorKind != ApiErrorKind.NotFound)
                return ApiResponse.FromFailure(home);
            if (!home.HasData)
            {
                if (!allowMissing) return OwnershipMismatch(lab.LabId);
                var registered = await FindVmAsync(binding.VmId).ConfigureAwait(false);
                if (!registered.Success) return ApiResponse.FromFailure(registered);
                return registered.HasData ? OwnershipMismatch(lab.LabId) : ApiResponse.Ok();
            }
            if (!Path.IsPathFullyQualified(home.Data!) ||
                !string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(home.Data!)), expectedHome, StringComparison.Ordinal) ||
                ResearchPathProbe.Inspect(ResearchPathProbe.Instance, expectedHome) is not FileAttributes attrs ||
                (attrs & FileAttributes.Directory) == 0)
                return OwnershipMismatch(lab.LabId);
            return ApiResponse.Ok();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return ApiResponse.Fail("lab.resource.accessDenied: could not safely establish lab resource ownership.",
                kind: ApiErrorKind.AccessDenied, exception: ex);
        }
    }

    private static ApiResponse OwnershipMismatch(string labId) =>
        ApiResponse.Fail($"lab.resource.identityMismatch: VM or disk does not belong to lab '{labId}'.",
            kind: ApiErrorKind.NotFound);

    private static Task<ApiResponse<string>> ReadVmHomeAsync(Guid vmId) =>
        WmiApi.QueryFirstAsync(
            $"SELECT ConfigurationDataRoot FROM Msvm_VirtualSystemSettingData WHERE {VmIdentity.SettingsPredicate(vmId)}",
            row => row["ConfigurationDataRoot"]?.ToString() ?? string.Empty);

    /// <inheritdoc />
    public Task<ApiResponse> StartVmAsync(Guid vmId, CancellationToken cancellationToken = default)
        => ExecutePowerAsync(vmId, VmPowerAction.Start, cancellationToken);

    /// <inheritdoc />
    public Task<ApiResponse> StopVmAsync(Guid vmId, CancellationToken cancellationToken = default)
        => ExecutePowerAsync(vmId, VmPowerAction.Stop, cancellationToken);

    /// <inheritdoc />
    public async Task<ApiResponse> DestroyVmAsync(Guid vmId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var registered = await FindVmAsync(vmId).ConfigureAwait(false);
        if (!registered.Success) return ApiResponse.FromFailure(registered);
        if (!registered.HasData) return ApiResponse.Ok();

        cancellationToken.ThrowIfCancellationRequested();
        // ResearchLabService owns filesystem cleanup after unregistering this VM.
        var delete = await VmDeleteService.DestroyVmAsync(vmId.ToString("D"), vmId).ConfigureAwait(false);
        if (delete.RegistrationState == VmRegistrationState.Unregistered) return ApiResponse.Ok();
        return ApiResponse.Fail(delete.Error ?? "lab.backend.destroyVm.deleteFailed", kind: ApiErrorKind.OperationFailed);
    }

    private static Task<ApiResponse<string>> FindVmAsync(Guid vmId) =>
        WmiApi.QueryFirstAsync(
            $"SELECT Name FROM Msvm_ComputerSystem WHERE {VmIdentity.ComputerSystemPredicate(vmId)}",
            row => row["Name"]?.ToString() ?? string.Empty);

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

    private static Task<ApiResponse> ExecutePowerAsync(Guid vmId, VmPowerAction action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return VmPowerService.ExecuteControlActionAsync(vmId, action);
    }

    /// <inheritdoc />
    /// <remarks>
    /// v1 note: <paramref name="kind"/> is captured in the returned record but not forced on
    /// Hyper-V. The checkpoint is created using the VM's current <c>UserSnapshotType</c>
    /// setting. A future ticket can wire real kind coercion via WMI; for now,
    /// the lab is a controlled domain and lab-owned checkpoints are reported as the
    /// VM's default kind.
    /// </remarks>
    public async Task<ApiResponse<System.Guid>> CreateCheckpointAsync(Guid vmId, string checkpointName,
        LabCheckpointKind kind, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var before = await VmCheckpointService.GetCheckpointNodesAsync(vmId).ConfigureAwait(false);
        if (!before.Success)
            return ApiResponse<System.Guid>.Fail(before.Error ?? "lab.backend.checkpoint.create.listBeforeFailed", kind: before.ErrorKind);
        HashSet<string> beforeIds = before.Data!
            .Where(n => n.NodeType == CheckpointNodeType.Snapshot)
            .Select(n => n.Id).ToHashSet(System.StringComparer.Ordinal);

        cancellationToken.ThrowIfCancellationRequested();
        var created = await VmCheckpointService.CreateSnapshotAsync(vmId).ConfigureAwait(false);
        if (!created.Success)
            return ApiResponse<System.Guid>.Fail(created.Error ?? "lab.backend.checkpoint.create.failed", kind: created.ErrorKind);

        var after = await VmCheckpointService.GetCheckpointNodesAsync(vmId).ConfigureAwait(false);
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
        var renamed = await VmCheckpointService.RenameSnapshotAsync(vmId, newNode, checkpointName).ConfigureAwait(false);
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
    public async Task<ApiResponse<IReadOnlyList<BackendCheckpoint>>> ListCheckpointsAsync(Guid vmId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var nodes = await VmCheckpointService.GetCheckpointNodesAsync(vmId).ConfigureAwait(false);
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
    public async Task<ApiResponse> RestoreCheckpointAsync(Guid vmId, Guid checkpointId, CancellationToken cancellationToken = default)
    {
        var node = await ResolveCheckpointAsync(vmId, checkpointId).ConfigureAwait(false);
        if (!node.Success) return ApiResponse.Fail(node.Error ?? "lab.backend.checkpoint.restore.resolveFailed", kind: node.ErrorKind);
        cancellationToken.ThrowIfCancellationRequested();

        return await VmCheckpointService.ApplySnapshotAsync(node.Data!, vmId).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ApiResponse> DeleteCheckpointAsync(Guid vmId, Guid checkpointId, CancellationToken cancellationToken = default)
    {
        var node = await ResolveCheckpointAsync(vmId, checkpointId).ConfigureAwait(false);
        if (!node.Success)
        {
            // Idempotent: a checkpoint that no longer exists is already deleted.
            if (node.ErrorKind == ApiErrorKind.NotFound) return ApiResponse.Ok();
            return ApiResponse.Fail(node.Error ?? "lab.backend.checkpoint.delete.resolveFailed", kind: node.ErrorKind);
        }
        cancellationToken.ThrowIfCancellationRequested();

        return await VmCheckpointService.DeleteSnapshotAsync(vmId, node.Data!).ConfigureAwait(false);
    }

    private static async Task<ApiResponse<CheckpointNode>> ResolveCheckpointAsync(Guid vmId, Guid checkpointId)
    {
        var nodes = await VmCheckpointService.GetCheckpointNodesAsync(vmId).ConfigureAwait(false);
        if (!nodes.Success)
            return ApiResponse<CheckpointNode>.Fail(nodes.Error ?? "lab.backend.checkpoint.resolve.listFailed", kind: nodes.ErrorKind);

        string wantId = checkpointId.ToString("D");
        CheckpointNode? match = nodes.Data!.FirstOrDefault(n =>
            n.NodeType == CheckpointNodeType.Snapshot && Guid.TryParse(n.VmId, out Guid owner) && owner == vmId &&
            string.Equals(n.Id, wantId, System.StringComparison.OrdinalIgnoreCase));
        if (match is null)
            return ApiResponse<CheckpointNode>.Fail(
                $"lab.backend.checkpoint.notFound: VM '{vmId:D}' has no checkpoint '{wantId}'.",
                kind: ApiErrorKind.NotFound);
        return ApiResponse<CheckpointNode>.Ok(match);
    }
}
