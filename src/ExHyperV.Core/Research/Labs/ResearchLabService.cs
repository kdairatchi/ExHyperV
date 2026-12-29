using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// File-backed <see cref="IResearchLabService"/> that delegates every
/// Hyper-V-touching operation to an <see cref="ILabHyperVBackend"/>.
/// </summary>
public sealed class ResearchLabService : IResearchLabService
{
    /// <summary>Lab manifest file name inside each workspace folder.</summary>
    public const string ManifestFileName = "lab.json";

    /// <summary>Differencing disk file name inside each workspace folder.</summary>
    public const string DifferencingDiskFileName = "lab.vhdx";

    private readonly ResearchSettings settings;
    private readonly ILabHyperVBackend backend;

    /// <summary>Create a service rooted at <see cref="ResearchSettings.Default"/>.</summary>
    public ResearchLabService(ILabHyperVBackend backend) : this(ResearchSettings.Default, backend) { }

    /// <summary>Create a service rooted at <paramref name="settings"/> with the given backend.</summary>
    public ResearchLabService(ResearchSettings settings, ILabHyperVBackend backend)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(backend);
        this.settings = settings;
        this.backend = backend;
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<Lab>> PlanAsync(ResolvedProfile resolved, string baseImagePath, string? displayName = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        if (string.IsNullOrWhiteSpace(baseImagePath))
            return ApiResponse<Lab>.Fail("lab.baseImagePath.required: baseImagePath must not be empty.",
                kind: ApiErrorKind.InvalidArgument);

        string labId = Guid.CreateVersion7().ToString("D");
        DateTime now = DateTime.UtcNow;
        string workspace = GetWorkspaceFolder(labId);
        string diffDiskPath = Path.Combine(workspace, DifferencingDiskFileName);
        string vmName = $"ExHyperV-Research-{labId}";

        Lab lab = new(
            LabId: labId,
            DisplayName: displayName,
            ProfileId: resolved.Profile.Id,
            ResolvedProfileSha256: resolved.Sha256,
            BaseImagePath: baseImagePath,
            DifferencingDiskPath: diffDiskPath,
            VmName: vmName,
            Vcpu: resolved.Profile.Resources.Vcpu,
            MemoryMiB: resolved.Profile.Resources.MemoryMiB,
            IsolationMode: resolved.Profile.Isolation.Mode,
            SwitchId: null,
            State: LabState.Planning,
            StateReason: null,
            CreatedAtUtc: now,
            LastTransitionAtUtc: now);

        return await WriteAsync(lab, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<Lab>> CreateAsync(string labId, CancellationToken cancellationToken = default)
    {
        ApiResponse<Lab> loaded = await GetAsync(labId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success || loaded.Data is null) return loaded;
        Lab lab = loaded.Data;

        if (lab.State != LabState.Planning)
            return ApiResponse<Lab>.Fail(
                $"lab.create.wrongState: Create requires Planning state (currently {lab.State}).",
                kind: ApiErrorKind.InvalidState);

        // Networked profiles: fail-closed on the scope invariant.
        // Reads the IsolationMode pinned on the Lab at plan time — the
        // authoritative check that covers custom overlay profiles with any
        // id, not just the built-in "-networked" naming convention.
        if (string.Equals(lab.IsolationMode, "networked", StringComparison.Ordinal))
        {
            Lab errored = lab with
            {
                State = LabState.Errored,
                StateReason = "lab.scope.notImplemented: networked profiles require a scope record, which is not yet implemented.",
                LastTransitionAtUtc = DateTime.UtcNow,
            };
            await WriteAsync(errored, cancellationToken).ConfigureAwait(false);
            return ApiResponse<Lab>.Fail(errored.StateReason!, kind: ApiErrorKind.Unsupported);
        }

        Directory.CreateDirectory(GetWorkspaceFolder(labId));

        // Step 1: create differencing disk.
        ApiResponse diffResult = await backend.CreateDifferencingDiskAsync(lab.BaseImagePath, lab.DifferencingDiskPath, cancellationToken).ConfigureAwait(false);
        if (!diffResult.Success)
        {
            Lab errored = lab with
            {
                State = LabState.Errored,
                StateReason = $"lab.disk.createFailed: {diffResult.Error}",
                LastTransitionAtUtc = DateTime.UtcNow,
            };
            await WriteAsync(errored, cancellationToken).ConfigureAwait(false);
            return ApiResponse<Lab>.Fail(errored.StateReason!, kind: ApiErrorKind.OperationFailed);
        }

        // Step 2: create VM. Resources were pinned at plan time from the resolved profile.
        ApiResponse vmResult = await backend.CreateVmAsync(lab.VmName, lab.DifferencingDiskPath, lab.Vcpu, lab.MemoryMiB, lab.SwitchId, cancellationToken).ConfigureAwait(false);
        if (!vmResult.Success)
        {
            // Cleanup: delete the diff disk we just created. Best-effort —
            // record cleanup failure in the state reason if it also fails.
            ApiResponse cleanup = await backend.DeleteDiskAsync(lab.DifferencingDiskPath, cancellationToken).ConfigureAwait(false);
            string compound = cleanup.Success
                ? $"lab.vm.createFailed: {vmResult.Error}"
                : $"lab.vm.createFailed: {vmResult.Error}. Cleanup of differencing disk also failed: {cleanup.Error}";
            Lab errored = lab with
            {
                State = LabState.Errored,
                StateReason = compound,
                LastTransitionAtUtc = DateTime.UtcNow,
            };
            await WriteAsync(errored, cancellationToken).ConfigureAwait(false);
            return ApiResponse<Lab>.Fail(errored.StateReason!, kind: ApiErrorKind.OperationFailed);
        }

        Lab provisioned = lab with
        {
            State = LabState.Provisioned,
            StateReason = null,
            LastTransitionAtUtc = DateTime.UtcNow,
        };
        return await WriteAsync(provisioned, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<Lab>> StartAsync(string labId, CancellationToken cancellationToken = default)
    {
        ApiResponse<Lab> loaded = await GetAsync(labId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success || loaded.Data is null) return loaded;
        Lab lab = loaded.Data;

        if (lab.State is not (LabState.Provisioned or LabState.Stopped))
            return ApiResponse<Lab>.Fail(
                $"lab.start.wrongState: Start requires Provisioned or Stopped (currently {lab.State}).",
                kind: ApiErrorKind.InvalidState);

        ApiResponse result = await backend.StartVmAsync(lab.VmName, cancellationToken).ConfigureAwait(false);
        if (!result.Success)
            return ApiResponse<Lab>.Fail(
                $"lab.start.backendFailed: {result.Error}",
                kind: ApiErrorKind.OperationFailed);

        return await WriteAsync(lab with
        {
            State = LabState.Running,
            LastTransitionAtUtc = DateTime.UtcNow,
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<Lab>> StopAsync(string labId, CancellationToken cancellationToken = default)
    {
        ApiResponse<Lab> loaded = await GetAsync(labId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success || loaded.Data is null) return loaded;
        Lab lab = loaded.Data;

        if (lab.State != LabState.Running)
            return ApiResponse<Lab>.Fail(
                $"lab.stop.wrongState: Stop requires Running (currently {lab.State}).",
                kind: ApiErrorKind.InvalidState);

        ApiResponse result = await backend.StopVmAsync(lab.VmName, cancellationToken).ConfigureAwait(false);
        if (!result.Success)
            return ApiResponse<Lab>.Fail(
                $"lab.stop.backendFailed: {result.Error}",
                kind: ApiErrorKind.OperationFailed);

        return await WriteAsync(lab with
        {
            State = LabState.Stopped,
            LastTransitionAtUtc = DateTime.UtcNow,
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<Lab>> DestroyAsync(string labId, LabConfirmation confirmation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(confirmation);
        if (!string.Equals(confirmation.Key, "destroy", StringComparison.Ordinal))
            return ApiResponse<Lab>.Fail(
                "lab.destroy.confirmationKey.required: DestroyAsync requires a LabConfirmation with Key='destroy'.",
                kind: ApiErrorKind.InvalidArgument);

        ApiResponse<Lab> loaded = await GetAsync(labId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success || loaded.Data is null) return loaded;
        Lab lab = loaded.Data;

        // Idempotent: a second destroy on an already-Destroyed lab is a success.
        if (lab.State == LabState.Destroyed) return ApiResponse<Lab>.Ok(lab);

        // Best-effort teardown. A failure in any backend call is logged into
        // StateReason but does not stop the transition to Destroyed, because
        // the researcher's intent is unambiguous.
        List<string> failures = [];

        ApiResponse vm = await backend.DestroyVmAsync(lab.VmName, cancellationToken).ConfigureAwait(false);
        if (!vm.Success) failures.Add($"VM destroy: {vm.Error}");

        ApiResponse disk = await backend.DeleteDiskAsync(lab.DifferencingDiskPath, cancellationToken).ConfigureAwait(false);
        if (!disk.Success) failures.Add($"disk delete: {disk.Error}");

        // Workspace folder — the lab's own directory. Does not touch the base image.
        string workspace = GetWorkspaceFolder(labId);
        try { if (Directory.Exists(workspace)) Directory.Delete(workspace, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            failures.Add($"workspace delete: {ex.Message}");
        }

        Lab destroyed = lab with
        {
            State = LabState.Destroyed,
            StateReason = failures.Count == 0 ? null : $"lab.destroy.partialCleanupFailed: {string.Join("; ", failures)}",
            LastTransitionAtUtc = DateTime.UtcNow,
        };

        // After folder deletion, the manifest no longer exists. For the
        // audit-trail, re-create the workspace folder and write the final
        // manifest. The disk is gone; the folder now holds only lab.json.
        Directory.CreateDirectory(workspace);
        return await WriteAsync(destroyed, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<Lab>> GetAsync(string labId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(labId))
            return ApiResponse<Lab>.Fail("lab.labId.required: labId must not be empty.",
                kind: ApiErrorKind.InvalidArgument);

        string manifestPath = GetManifestPath(labId);
        if (!File.Exists(manifestPath))
            return ApiResponse<Lab>.Fail($"lab.notFound: no manifest for labId '{labId}'.",
                kind: ApiErrorKind.NotFound);

        try
        {
            await using FileStream stream = File.OpenRead(manifestPath);
            Lab? lab = await JsonSerializer.DeserializeAsync(stream, LabJsonContext.Default.Lab, cancellationToken).ConfigureAwait(false);
            if (lab is null)
                return ApiResponse<Lab>.Fail($"lab.manifest.null: manifest for '{labId}' deserialised to null.",
                    kind: ApiErrorKind.InvalidArgument);
            return ApiResponse<Lab>.Ok(lab);
        }
        catch (JsonException ex)
        {
            return ApiResponse<Lab>.Fail($"lab.manifest.malformed: {ex.Message}",
                kind: ApiErrorKind.InvalidArgument, exception: ex);
        }
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<LabCheckpoint>> CreateCheckpointAsync(string labId, string name,
        LabCheckpointKind kind = LabCheckpointKind.Standard, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            return ApiResponse<LabCheckpoint>.Fail("lab.checkpoint.name.required: name must not be empty.",
                kind: ApiErrorKind.InvalidArgument);

        ApiResponse<Lab> loaded = await GetAsync(labId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success || loaded.Data is null) return ApiResponse<LabCheckpoint>.Fail(loaded.Error!, kind: loaded.ErrorKind);
        Lab lab = loaded.Data;

        if (lab.State is not (LabState.Provisioned or LabState.Running or LabState.Stopped))
            return ApiResponse<LabCheckpoint>.Fail(
                $"lab.checkpoint.wrongState: Checkpoint requires Provisioned, Running or Stopped (currently {lab.State}).",
                kind: ApiErrorKind.InvalidState);

        // Enforce MaxCheckpointsPerLab before reaching the backend.
        ApiResponse<IReadOnlyList<BackendCheckpoint>> existing = await backend.ListCheckpointsAsync(lab.VmName, cancellationToken).ConfigureAwait(false);
        if (!existing.Success) return ApiResponse<LabCheckpoint>.Fail(
            $"lab.checkpoint.listFailed: {existing.Error}", kind: existing.ErrorKind);
        int cap = settings.Limits.MaxCheckpointsPerLab;
        if (existing.Data!.Count >= cap)
            return ApiResponse<LabCheckpoint>.Fail(
                $"lab.checkpoint.limitReached: lab '{labId}' holds {existing.Data!.Count}/{cap} checkpoints.",
                kind: ApiErrorKind.InvalidState);

        if (existing.Data!.Any(c => string.Equals(c.Name, name, StringComparison.Ordinal)))
            return ApiResponse<LabCheckpoint>.Fail(
                $"lab.checkpoint.nameConflict: lab '{labId}' already has a checkpoint named '{name}'.",
                kind: ApiErrorKind.Conflict);

        ApiResponse<Guid> create = await backend.CreateCheckpointAsync(lab.VmName, name, kind, cancellationToken).ConfigureAwait(false);
        if (!create.Success) return ApiResponse<LabCheckpoint>.Fail(
            $"lab.checkpoint.createFailed: {create.Error}", kind: create.ErrorKind);

        // Read back the record so timestamp + parent are authoritative from Hyper-V.
        ApiResponse<IReadOnlyList<BackendCheckpoint>> after = await backend.ListCheckpointsAsync(lab.VmName, cancellationToken).ConfigureAwait(false);
        if (!after.Success) return ApiResponse<LabCheckpoint>.Fail(
            $"lab.checkpoint.listAfterCreateFailed: {after.Error}", kind: after.ErrorKind);
        BackendCheckpoint? row = after.Data!.FirstOrDefault(c => c.Id == create.Data);
        if (row is null) return ApiResponse<LabCheckpoint>.Fail(
            $"lab.checkpoint.createdNotFound: checkpoint id {create.Data:D} not present after create.",
            kind: ApiErrorKind.OperationFailed);
        return ApiResponse<LabCheckpoint>.Ok(new LabCheckpoint(row.Id, row.Name, row.CreatedAtUtc, row.ParentId, row.Kind));
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<IReadOnlyList<LabCheckpoint>>> ListCheckpointsAsync(string labId,
        CancellationToken cancellationToken = default)
    {
        ApiResponse<Lab> loaded = await GetAsync(labId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success || loaded.Data is null)
            return ApiResponse<IReadOnlyList<LabCheckpoint>>.Fail(loaded.Error!, kind: loaded.ErrorKind);
        Lab lab = loaded.Data;

        ApiResponse<IReadOnlyList<BackendCheckpoint>> result = await backend.ListCheckpointsAsync(lab.VmName, cancellationToken).ConfigureAwait(false);
        if (!result.Success) return ApiResponse<IReadOnlyList<LabCheckpoint>>.Fail(
            $"lab.checkpoint.listFailed: {result.Error}", kind: result.ErrorKind);
        IReadOnlyList<LabCheckpoint> mapped = result.Data!
            .Select(c => new LabCheckpoint(c.Id, c.Name, c.CreatedAtUtc, c.ParentId, c.Kind)).ToList();
        return ApiResponse<IReadOnlyList<LabCheckpoint>>.Ok(mapped);
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<Lab>> RestoreCheckpointAsync(string labId, Guid checkpointId,
        LabConfirmation confirmation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(confirmation);
        if (!string.Equals(confirmation.Key, "restore", StringComparison.Ordinal))
            return ApiResponse<Lab>.Fail(
                "lab.checkpoint.restore.confirmationKey.required: RestoreCheckpointAsync requires a LabConfirmation with Key='restore'.",
                kind: ApiErrorKind.InvalidArgument);

        ApiResponse<Lab> loaded = await GetAsync(labId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success || loaded.Data is null) return loaded;
        Lab lab = loaded.Data;

        if (lab.State is not (LabState.Provisioned or LabState.Running or LabState.Stopped))
            return ApiResponse<Lab>.Fail(
                $"lab.checkpoint.restore.wrongState: Restore requires Provisioned, Running or Stopped (currently {lab.State}).",
                kind: ApiErrorKind.InvalidState);

        ApiResponse restore = await backend.RestoreCheckpointAsync(lab.VmName, checkpointId, cancellationToken).ConfigureAwait(false);
        if (!restore.Success) return ApiResponse<Lab>.Fail(
            $"lab.checkpoint.restore.backendFailed: {restore.Error}", kind: restore.ErrorKind);

        return await WriteAsync(lab with
        {
            RestoredFromCheckpointId = checkpointId,
            LastTransitionAtUtc = DateTime.UtcNow,
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<ApiResponse> DeleteCheckpointAsync(string labId, Guid checkpointId,
        LabConfirmation confirmation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(confirmation);
        if (!string.Equals(confirmation.Key, "deleteCheckpoint", StringComparison.Ordinal))
            return ApiResponse.Fail(
                "lab.checkpoint.delete.confirmationKey.required: DeleteCheckpointAsync requires a LabConfirmation with Key='deleteCheckpoint'.",
                kind: ApiErrorKind.InvalidArgument);

        ApiResponse<Lab> loaded = await GetAsync(labId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success || loaded.Data is null)
            return ApiResponse.Fail(loaded.Error!, kind: loaded.ErrorKind);
        Lab lab = loaded.Data;

        ApiResponse result = await backend.DeleteCheckpointAsync(lab.VmName, checkpointId, cancellationToken).ConfigureAwait(false);
        if (!result.Success) return ApiResponse.Fail(
            $"lab.checkpoint.delete.backendFailed: {result.Error}", kind: result.ErrorKind);
        return ApiResponse.Ok();
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> ListIds()
    {
        string root = settings.Paths.Workspaces;
        if (!Directory.Exists(root)) return [];

        List<string> ids = [];
        foreach (string dir in Directory.EnumerateDirectories(root))
        {
            if (File.Exists(Path.Combine(dir, ManifestFileName)))
                ids.Add(Path.GetFileName(dir));
        }
        ids.Sort(StringComparer.Ordinal);
        return ids;
    }

    private async Task<ApiResponse<Lab>> WriteAsync(Lab lab, CancellationToken cancellationToken)
    {
        try
        {
            string folder = GetWorkspaceFolder(lab.LabId);
            Directory.CreateDirectory(folder);
            string manifestPath = Path.Combine(folder, ManifestFileName);
            await using (FileStream stream = File.Create(manifestPath))
            {
                await JsonSerializer.SerializeAsync(stream, lab, LabJsonContext.Default.Lab, cancellationToken).ConfigureAwait(false);
            }
            return ApiResponse<Lab>.Ok(lab);
        }
        catch (IOException ex)
        {
            return ApiResponse<Lab>.Fail($"lab.manifest.writeFailed: {ex.Message}",
                kind: ApiErrorKind.OperationFailed, exception: ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ApiResponse<Lab>.Fail($"lab.manifest.accessDenied: {ex.Message}",
                kind: ApiErrorKind.AccessDenied, exception: ex);
        }
    }

    private string GetWorkspaceFolder(string labId) => Path.Combine(settings.Paths.Workspaces, labId);
    private string GetManifestPath(string labId) => Path.Combine(GetWorkspaceFolder(labId), ManifestFileName);
}
