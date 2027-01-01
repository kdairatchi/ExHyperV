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
    private readonly IResearchSettingsAccessor? accessor;
    private readonly ILabHyperVBackend backend;
    private readonly IResearchPathProbe pathProbe;
    private readonly LabPreflightGate preflight;
    private readonly Func<Stream, Lab, CancellationToken, Task> serialize;
    private readonly TimeSpan mutationTimeout;

    /// <summary>
    /// R-09 ORACLE closure: process-local, operation-keyed reservation
    /// ledger for checkpoint creates. Each entry is an in-flight or
    /// ambiguous submission, keyed by the <see cref="PendingCheckpointReservation.OperationId"/>
    /// the service mints before calling the backend. Each owned folder
    /// (the R-09 lock key) has its own sub-dictionary so reservations do
    /// not bleed across labs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The ledger replaces the earlier count-based inference
    /// (<c>int</c> per folder with opportunistic name/count release).
    /// Under that inference a matching-named unrelated arrival could
    /// misattribute itself to our submission and silently release the
    /// reservation, which ORACLE flagged as the R-09 residual P0.
    /// </para>
    /// <para>
    /// Lifecycle: add a reservation BEFORE submitting a checkpoint create;
    /// remove it only when we have authoritative evidence for THAT
    /// specific operation — the backend returned a concrete success
    /// <see cref="Guid"/>, or a deterministic failure whose
    /// <see cref="ApiResponse.ErrorKind"/> is NOT
    /// <see cref="ApiErrorKind.OutcomeUnknown"/>. OutcomeUnknown,
    /// backend throws, and reconcile-list failures preserve the
    /// reservation — the safer choice when the outcome is ambiguous.
    /// </para>
    /// <para>
    /// Restart semantics: reservations are process-local. A service
    /// re-instantiation starts with an empty ledger and re-opens capacity
    /// by construction. Durable reservation state would require a
    /// file-backed ledger colocated with the lab manifest; the bounded
    /// design decision here is that within a live service instance the
    /// cap is conservatively closed, and operator-visible recovery is a
    /// service restart.
    /// </para>
    /// </remarks>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, System.Collections.Concurrent.ConcurrentDictionary<Guid, PendingCheckpointReservation>> pendingCheckpointReservations =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Record of a single unresolved checkpoint-create submission. The
    /// <see cref="OperationId"/> is a process-local Guid minted by the
    /// service (not the Hyper-V checkpoint id, which OutcomeUnknown
    /// cannot tell us). <see cref="Name"/> and <see cref="RequestedAtUtc"/>
    /// are diagnostic only — they are NOT used to release the
    /// reservation, because an unrelated arrival could otherwise steal
    /// the attribution.
    /// </summary>
    private sealed record PendingCheckpointReservation(Guid OperationId, string Name, DateTime RequestedAtUtc);

    /// <summary>Create a service rooted at <see cref="ResearchSettings.Default"/>.</summary>
    public ResearchLabService(ILabHyperVBackend backend) : this(ResearchSettings.Default, backend) { }

    /// <summary>Create a service rooted at <paramref name="settings"/> with the given backend.</summary>
    public ResearchLabService(ResearchSettings settings, ILabHyperVBackend backend)
        : this(settings, backend, ResearchPathProbe.Instance) { }

    internal ResearchLabService(ResearchSettings settings, ILabHyperVBackend backend, IResearchPathProbe pathProbe,
        LabPreflightGate? preflight = null, Func<Stream, Lab, CancellationToken, Task>? serialize = null,
        IResearchSettingsAccessor? accessor = null, TimeSpan? mutationTimeout = null)
    {
        this.pathProbe = pathProbe;
        this.preflight = preflight ?? new LabPreflightGate();
        this.serialize = serialize ?? ((stream, lab, token) =>
            JsonSerializer.SerializeAsync(stream, lab, LabJsonContext.Default.Lab, token));
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(backend);
        this.settings = settings;
        this.accessor = accessor;
        this.backend = backend;
        this.mutationTimeout = mutationTimeout ?? ResearchRunTransaction.DefaultTimeout;
    }

    /// <summary>
    /// R-06: accessor-backed construction. Operations that enforce
    /// overlay-controllable policy (today: checkpoint cap) load a per-operation
    /// snapshot via <paramref name="accessor"/> so overlay writes reach the
    /// check without a process restart. Path and seam deps stay on
    /// <paramref name="settings"/>: only the Limits read for the cap check
    /// is switched over, keeping the blast radius small.
    /// </summary>
    internal ResearchLabService(ResearchSettings settings, ILabHyperVBackend backend,
        IResearchSettingsAccessor accessor)
        : this(settings, backend, ResearchPathProbe.Instance, accessor: accessor)
    {
        ArgumentNullException.ThrowIfNull(accessor);
    }

    /// <summary>
    /// R-06: load the per-operation settings snapshot. When this service
    /// was constructed without an accessor, returns the frozen settings
    /// (policy drift immaterial for that path). When constructed with one,
    /// the accessor's Fail (malformed overlay, locked file, invariant
    /// override detected, cancellation) propagates to the caller unchanged —
    /// never a silent fall-back to <see cref="ResearchSettings.Default"/>.
    /// </summary>
    private async System.Threading.Tasks.ValueTask<ApiResponse<ResearchSettings>> LoadOperationSettingsAsync(CancellationToken cancellationToken)
    {
        if (accessor is null) return ApiResponse<ResearchSettings>.Ok(settings);
        return await accessor.GetCurrentAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// R-09: per-lab transaction. Every mutating method runs inside the
    /// lock keyed by the resolved owned folder, so two callers cannot
    /// interleave read / policy-check / backend / write. The
    /// underlying table is shared with <see cref="ResearchRunTransaction"/>
    /// — the lock is a process-local per-directory semaphore and the
    /// run/lab namespaces do not collide (different roots).
    /// </summary>
    /// <remarks>
    /// The body runs with a fresh read-from-disk of the lab (no stale
    /// caller-side <c>Lab</c> is passed through) so state transitions
    /// re-check against the current manifest inside the critical
    /// section. Timeout surfaces as <see cref="CoreErrorCode.OperationTimedOut"/>
    /// under the <c>lab.lock.timeout</c> dotted code.
    /// </remarks>
    private async Task<ApiResponse<T>> WithLabLockAsync<T>(
        string labId,
        Func<ResolvedResearchPath, CancellationToken, Task<ApiResponse<T>>> body,
        CancellationToken cancellationToken)
    {
        ApiResponse<ResolvedResearchPath> resolved = ResearchIdentity.ResolveLab(settings, labId);
        if (!resolved.Success || resolved.Data is null)
            return ApiResponse<T>.Fail(resolved.Error!, kind: resolved.ErrorKind, exception: resolved.Exception);

        using ResearchRunTransaction? transaction = await ResearchRunTransaction.AcquireAsync(
            resolved.Data.OwnedFolder, mutationTimeout, cancellationToken).ConfigureAwait(false);
        if (transaction is null)
            return ApiResponse<T>.Fail(
                    "lab.lock.timeout: another update to this lab is still active.",
                    kind: ApiErrorKind.OperationFailed)
                .WithDiagnostic(CoreErrorCode.OperationTimedOut);

        return await body(resolved.Data, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Non-generic overload for methods that return a bare
    /// <see cref="ApiResponse"/>. Mirrors <see cref="WithLabLockAsync{T}"/>.
    /// </summary>
    private async Task<ApiResponse> WithLabLockAsync(
        string labId,
        Func<ResolvedResearchPath, CancellationToken, Task<ApiResponse>> body,
        CancellationToken cancellationToken)
    {
        ApiResponse<ResolvedResearchPath> resolved = ResearchIdentity.ResolveLab(settings, labId);
        if (!resolved.Success || resolved.Data is null)
            return ApiResponse.Fail(resolved.Error!, kind: resolved.ErrorKind, exception: resolved.Exception);

        using ResearchRunTransaction? transaction = await ResearchRunTransaction.AcquireAsync(
            resolved.Data.OwnedFolder, mutationTimeout, cancellationToken).ConfigureAwait(false);
        if (transaction is null)
            return ApiResponse.Fail(
                    "lab.lock.timeout: another update to this lab is still active.",
                    kind: ApiErrorKind.OperationFailed)
                .WithDiagnostic(CoreErrorCode.OperationTimedOut);

        return await body(resolved.Data, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<Lab>> PlanAsync(ResolvedProfile resolved, string baseImagePath, string? displayName = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        if (string.IsNullOrWhiteSpace(baseImagePath))
            return ApiResponse<Lab>.Fail("lab.baseImagePath.required: baseImagePath must not be empty.",
                kind: ApiErrorKind.InvalidArgument);

        try { baseImagePath = Path.GetFullPath(baseImagePath); }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException)
        {
            return ApiResponse<Lab>.Fail("lab.baseImagePath.invalid: base image path is invalid.",
                kind: ApiErrorKind.InvalidArgument, exception: ex);
        }

        // R-05: bound the researcher-supplied path to the configured
        // BaseImages root (or the approved alternative, when set). The
        // reparse-point refusal comes BEFORE the read check so a
        // symlink escape does not leak a read into the target file.
        ApiResponse<Lab> boundsCheck = CheckBaseImageBounds(baseImagePath);
        if (!boundsCheck.Success) return boundsCheck;

        // Pin a plan-time header+size SHA-256 so a mid-flight parent
        // swap between plan and create fails closed. Header-only keeps
        // the measurement O(KB), not O(image size).
        ApiResponse<string> bound = await ComputeBaseImageBoundHashAsync(baseImagePath, cancellationToken).ConfigureAwait(false);
        if (!bound.Success || bound.Data is null)
            return ApiResponse<Lab>.Fail(bound.Error!, kind: bound.ErrorKind, exception: bound.Exception);

        string labId = Guid.CreateVersion7().ToString("D");
        // Resolve the freshly-generated id to produce the canonical owned
        // folder; Plan is the first filesystem touch for this lab.
        ApiResponse<ResolvedResearchPath> labPath = ResearchIdentity.ResolveLab(settings, labId);
        if (!labPath.Success || labPath.Data is null)
            return ApiResponse<Lab>.Fail(labPath.Error!, kind: labPath.ErrorKind, exception: labPath.Exception);
        DateTime now = DateTime.UtcNow;
        string workspace = labPath.Data.OwnedFolder;
        string diffDiskPath = Path.Combine(workspace, DifferencingDiskFileName);
        string vmName = GetVmName(labId);

        Lab lab = new Lab(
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
            LastTransitionAtUtc: now,
            DiskGiB: resolved.Profile.Resources.DiskGiB)
        {
            BaseImageBoundHash = bound.Data,
        };

        return await WriteAsync(lab, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// R-05 plan-time gate: extension, configured-root containment,
    /// workspace-root refusal, reparse-point refusal. Exists + readable
    /// is checked by <see cref="ComputeBaseImageBoundHashAsync"/>.
    /// </summary>
    /// <remarks>
    /// ORACLE R-05 closure: the first check is an idempotence test
    /// against <see cref="Path.GetFullPath(string)"/>. Plan is the one
    /// authoritative canonicalisation site; every other call (Create's
    /// revalidation, preflight, hash, provisioning) consumes the value
    /// persisted by Plan. A noncanonical persisted value only arises
    /// from a tampered or externally-written manifest, and failing here
    /// keeps the checked path and the acted-on path the same bytes.
    /// </remarks>
    private ApiResponse<Lab> CheckBaseImageBounds(string canonicalPath)
    {
        string normalised;
        try { normalised = Path.GetFullPath(canonicalPath); }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException)
        {
            return ApiResponse<Lab>.Fail(
                $"lab.baseImagePath.invalid: base image path '{canonicalPath}' is not a valid filesystem path.",
                kind: ApiErrorKind.InvalidArgument, exception: ex);
        }
        if (!string.Equals(normalised, canonicalPath, StringComparison.Ordinal))
            return ApiResponse<Lab>.Fail(
                $"lab.baseImagePath.notCanonical: persisted base image path '{canonicalPath}' is not in canonical form (expected '{normalised}'). Plan canonicalises once; a noncanonical persisted value indicates a tampered or externally-written manifest. Re-plan to bind the current base image.",
                kind: ApiErrorKind.InvalidArgument);

        if (!string.Equals(Path.GetExtension(canonicalPath), ".vhdx", StringComparison.OrdinalIgnoreCase))
            return ApiResponse<Lab>.Fail(
                $"lab.baseImagePath.unsupportedExtension: base image must have a .vhdx extension (got '{Path.GetExtension(canonicalPath)}').",
                kind: ApiErrorKind.InvalidArgument);

        string canonicalWorkspaces = Path.GetFullPath(settings.Paths.Workspaces);
        if (IsDescendantOf(canonicalPath, canonicalWorkspaces))
            return ApiResponse<Lab>.Fail(
                $"lab.baseImagePath.insideWorkspaces: base image at '{canonicalPath}' is a descendant of Paths.Workspaces — workspace descendants are another lab's disposable disks.",
                kind: ApiErrorKind.InvalidArgument);

        string canonicalBaseImages = Path.GetFullPath(settings.Paths.BaseImages);
        bool underPrimary = IsDescendantOf(canonicalPath, canonicalBaseImages);
        bool underAlternative = false;
        if (!underPrimary && !string.IsNullOrWhiteSpace(settings.Paths.ApprovedAlternativeBaseImages))
        {
            string alt = Path.GetFullPath(settings.Paths.ApprovedAlternativeBaseImages!);
            underAlternative = IsDescendantOf(canonicalPath, alt);
        }
        if (!underPrimary && !underAlternative)
            return ApiResponse<Lab>.Fail(
                $"lab.baseImagePath.outsideApprovedRoot: base image at '{canonicalPath}' must be a descendant of Paths.BaseImages ('{canonicalBaseImages}') or of Paths.ApprovedAlternativeBaseImages.",
                kind: ApiErrorKind.InvalidArgument);

        // R-05 ORACLE P0: walk every ancestor component (leaf included). A
        // linked parent directory beneath BaseImages would otherwise let an
        // ordinary file under it pass lexical containment but still resolve
        // outside the configured root. EnsureNoReparseAncestors swallows
        // non-existent ancestors — the read check below surfaces that as
        // lab.baseImagePath.missing so failure modes stay distinguishable.
        try
        {
            ReparsePointSafety.EnsureNoReparseAncestors(canonicalPath);
        }
        catch (IOException ex) when (ReparsePointSafety.IsReparseRejection(ex))
        {
            return ApiResponse<Lab>.Fail(
                $"lab.baseImagePath.reparsePoint: base image at '{canonicalPath}' resolves through a reparse point (symlink/junction). Reparse-point ancestors can escape the configured BaseImages root. ({ex.Message})",
                kind: ApiErrorKind.InvalidArgument,
                exception: ex);
        }

        return ApiResponse<Lab>.Ok(null!);
    }

    private static bool IsDescendantOf(string candidate, string ancestor)
    {
        string a = ancestor.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string c = candidate.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (c.Length <= a.Length) return false;
        if (!c.StartsWith(a, StringComparison.OrdinalIgnoreCase)) return false;
        char boundary = c[a.Length];
        return boundary == Path.DirectorySeparatorChar || boundary == Path.AltDirectorySeparatorChar;
    }

    private const int BaseImageHeaderBytes = 64 * 1024;

    private static async Task<ApiResponse<string>> ComputeBaseImageBoundHashAsync(string canonicalPath, CancellationToken cancellationToken)
    {
        byte[] header;
        long size;
        try
        {
            using FileStream stream = new(canonicalPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            size = stream.Length;
            int toRead = (int)Math.Min(size, BaseImageHeaderBytes);
            header = new byte[toRead];
            int offset = 0;
            while (offset < toRead)
            {
                int n = await stream.ReadAsync(header.AsMemory(offset, toRead - offset), cancellationToken).ConfigureAwait(false);
                if (n <= 0) break;
                offset += n;
            }
            if (offset < toRead) Array.Resize(ref header, offset);
        }
        catch (FileNotFoundException ex)
        {
            return ApiResponse<string>.Fail($"lab.baseImagePath.missing: {ex.Message}",
                kind: ApiErrorKind.NotFound, exception: ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ApiResponse<string>.Fail($"lab.baseImagePath.readable.failed: {ex.Message}",
                kind: ApiErrorKind.AccessDenied, exception: ex);
        }
        catch (Exception ex) when (ex is IOException or DirectoryNotFoundException)
        {
            return ApiResponse<string>.Fail($"lab.baseImagePath.readable.failed: {ex.Message}",
                kind: ApiErrorKind.OperationFailed, exception: ex);
        }

        using var sha = System.Security.Cryptography.SHA256.Create();
        byte[] sizeBytes = new byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(sizeBytes, size);
        sha.TransformBlock(header, 0, header.Length, null, 0);
        sha.TransformFinalBlock(sizeBytes, 0, sizeBytes.Length);
        return ApiResponse<string>.Ok(Convert.ToHexString(sha.Hash!).ToLowerInvariant());
    }

    /// <inheritdoc/>
    public Task<ApiResponse<Lab>> CreateAsync(string labId, CancellationToken cancellationToken = default)
        => WithLabLockAsync<Lab>(labId, (resolved, ct) => CreateAsyncLocked(labId, ct), cancellationToken);

    private async Task<ApiResponse<Lab>> CreateAsyncLocked(string labId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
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

        // Use the canonical workspace path resolved against the lab's
        // manifest-bound id (loaded above by GetAsync).
        ApiResponse<ResolvedResearchPath> createPath = ResearchIdentity.ResolveLab(settings, lab.LabId);
        if (!createPath.Success || createPath.Data is null)
            return ApiResponse<Lab>.Fail(createPath.Error!, kind: createPath.ErrorKind, exception: createPath.Exception);

        // R-05 ORACLE P0: revalidate ancestor ownership and approved-root
        // containment BEFORE preflight reads the base image. A configured
        // root that changed between plan and create, or a symlink that
        // was introduced after plan, must refuse here — the preflight
        // readability check previously fired first and leaked a read
        // into the target file on a bad path.
        ApiResponse<Lab> createBounds = CheckBaseImageBounds(lab.BaseImagePath);
        if (!createBounds.Success) return createBounds;

        // R-05 ORACLE P0: legacy plans without a pinned bound hash must
        // fail closed. New plans always carry it; the only plans that do
        // not are pre-R-05 manifests or external writes. The correct
        // recovery is re-plan, not proceed-with-no-identity-check.
        if (string.IsNullOrEmpty(lab.BaseImageBoundHash))
            return ApiResponse<Lab>.Fail(
                $"lab.baseImage.boundHash.required: plan for lab '{labId}' has no pinned base-image header+size hash. Re-plan to bind the current base image.",
                kind: ApiErrorKind.InvalidState);

        ApiResponse<LabHostFacts> admission = await preflight.AdmitAsync(
            lab, createPath.Data.OwnedFolder, cancellationToken).ConfigureAwait(false);
        if (!admission.Success || admission.Data is null) return ApiResponse<Lab>.FromFailure(admission);

        // Recheck the persisted plan and lifetime after measurement, before the first provisioning effect.
        ApiResponse<Lab> current = await GetAsync(labId, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!current.Success) return current;
        if (current.Data != lab)
            return ApiResponse<Lab>.Fail("lab.preflight.mismatch: the lab plan changed before provisioning.",
                kind: ApiErrorKind.InvalidState);
        ApiResponse freshness = preflight.CheckFreshness(admission.Data);
        if (!freshness.Success) return ApiResponse<Lab>.FromFailure(freshness);

        cancellationToken.ThrowIfCancellationRequested();

        // R-05: re-verify the plan-time pinned header+size SHA-256.
        // A mid-flight parent swap (file replaced between Plan and
        // Create) produces a different hash and is refused before any
        // backend call. Unbound plans were already refused above — this
        // branch is unconditional.
        ApiResponse<string> recomputed = await ComputeBaseImageBoundHashAsync(lab.BaseImagePath, cancellationToken).ConfigureAwait(false);
        if (!recomputed.Success || recomputed.Data is null)
            return ApiResponse<Lab>.Fail(recomputed.Error!, kind: recomputed.ErrorKind, exception: recomputed.Exception);
        if (!string.Equals(recomputed.Data, lab.BaseImageBoundHash, StringComparison.OrdinalIgnoreCase))
            return ApiResponse<Lab>.Fail(
                $"lab.baseImage.hashMismatch: base image at '{lab.BaseImagePath}' changed between plan and create (pinned header+size hash does not match). Re-plan to bind to the current image.",
                kind: ApiErrorKind.InvalidState);

        Directory.CreateDirectory(createPath.Data.OwnedFolder);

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
        ApiResponse<LabResourceBinding> vmResult = await backend.CreateVmAsync(lab.VmName, lab.DifferencingDiskPath, lab.Vcpu, lab.MemoryMiB, lab.SwitchId, cancellationToken).ConfigureAwait(false);
        if (!vmResult.Success || vmResult.Data is null)
        {
            // Cleanup: delete the diff disk we just created. Best-effort —
            // record cleanup failure in the state reason if it also fails.
            if (vmResult.ErrorKind == ApiErrorKind.OutcomeUnknown)
                return ApiResponse<Lab>.FromFailure(vmResult);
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
            Resources = vmResult.Data,
            State = LabState.Provisioned,
            StateReason = null,
            LastTransitionAtUtc = DateTime.UtcNow,
        };
        ApiResponse<Lab> publishResult;
        try
        {
            publishResult = await WriteAsync(provisioned, cancellationToken).ConfigureAwait(false);
            if (publishResult.Success) return publishResult;
        }
        catch (OperationCanceledException)
        {
            // Cancellation during the final publish still leaves us with a
            // VM and disk created in Hyper-V. Compensate best-effort using
            // CancellationToken.None so the caller's cancellation does not
            // leak resources. Then re-throw to honor the cancellation
            // contract (R-08: cancellation propagates as OCE).
            await CompensateForUnpublishablePlan(lab, vmResult.Data,
                publishError: "operation cancelled before manifest was published",
                cancellationToken: CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        // Non-cancellation publication failure: run ownership-checked
        // compensation on the resources we just created, then surface a
        // structured error so GetAsync and callers can distinguish this
        // from a disk/vm failure or a never-ran create.
        return await CompensateForUnpublishablePlan(lab, vmResult.Data,
            publishError: publishResult.Error!,
            cancellationToken: cancellationToken,
            publishException: publishResult.Exception).ConfigureAwait(false);
    }

    /// <summary>
    /// Tear down the VM+disk this call just created when the final
    /// Provisioned-state manifest write fails. Ownership of the resources
    /// is self-evident: both identities come from the just-completed
    /// backend calls within this same <c>CreateAsync</c> invocation.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This runs even if <paramref name="cancellationToken"/> is cancelled
    /// — the cleanup is forwarded as best-effort; leaking a Hyper-V VM
    /// is worse than ignoring a late cancellation on the compensation
    /// path. The caller still sees the underlying failure or cancellation
    /// at the method boundary.
    /// </para>
    /// <para>
    /// On top of the resource cleanup the method attempts an
    /// <c>Errored</c>-state manifest write so a later <c>GetAsync</c>
    /// surfaces the failure. The attempt is best-effort: if the serializer
    /// is still broken, the manifest stays at its pre-call state and the
    /// caller learns about the outcome through the returned error.
    /// </para>
    /// </remarks>
    private async Task<ApiResponse<Lab>> CompensateForUnpublishablePlan(
        Lab lab, LabResourceBinding binding, string publishError,
        CancellationToken cancellationToken, Exception? publishException = null)
    {
        List<string> compensationNotes = [];

        // Step 1: destroy the VM. The GUID comes from vmResult.Data (just
        // returned by CreateVmAsync in this same CreateAsync invocation);
        // the disk path is the canonical owned path we computed before
        // CreateDifferencingDiskAsync. Neither can correspond to an
        // unrelated lab's resources.
        ApiResponse vmDown = await backend.DestroyVmAsync(binding.VmId, cancellationToken).ConfigureAwait(false);

        if (!vmDown.Success)
        {
            // VM destroy failed. Retain the disk: deleting a VHDX that is
            // still attached to a live VM can corrupt the running guest.
            // Both orphan identities surface for operator recovery; the
            // disk file remains on disk at lab.DifferencingDiskPath and
            // the VM remains registered under binding.VmId.
            compensationNotes.Add($"vm destroy failed: {vmDown.Error}");
            compensationNotes.Add(
                $"disk retained: VM {binding.VmId:D} may still own disk '{lab.DifferencingDiskPath}'.");
        }
        else
        {
            // Step 2: reuse the existing ownership validation seam. Build
            // a transient Lab-with-binding (lab.Resources was null during
            // the initial write path) and ask the backend to verify the
            // disk identity — allowMissing:true because the VM was just
            // destroyed and should no longer be registered.
            Lab labWithBinding = lab with { Resources = binding };
            ApiResponse ownership = await backend.VerifyOwnershipAsync(
                labWithBinding, allowMissing: true, cancellationToken).ConfigureAwait(false);
            if (!ownership.Success)
            {
                // Ownership verification failed — the disk at the expected
                // path might not be the one we created. Retain it; the
                // operator needs to inspect before anything else deletes
                // those bytes.
                compensationNotes.Add(
                    $"disk retained: ownership verification before cleanup failed: {ownership.Error}");
            }
            else
            {
                // Step 3: delete the disk. Any backend failure here still
                // surfaces an orphan to the operator.
                ApiResponse diskDown = await backend.DeleteDiskAsync(
                    lab.DifferencingDiskPath, cancellationToken).ConfigureAwait(false);
                if (!diskDown.Success)
                    compensationNotes.Add($"disk delete failed: {diskDown.Error}");
            }
        }

        string compensationSummary = compensationNotes.Count == 0
            ? "Compensation deleted the VM and disk this call created."
            : $"Compensation partially failed: {string.Join("; ", compensationNotes)}.";
        string erroredReason = $"lab.create.publicationFailed: {publishError}. {compensationSummary}";

        // Best-effort Errored manifest write — gives GetAsync something
        // to surface. The Resources binding is preserved so an operator
        // reading the manifest learns the VM GUID + disk path for
        // manual cleanup when compensation partially or fully failed.
        // If this ALSO fails, AtomicResearchManifest's staging+move
        // pattern leaves the prior (Planning) manifest bytes intact; the
        // Fail envelope then carries the recovery-publication failure so
        // the caller does not assume GetAsync reflects the current state.
        Lab errored = lab with
        {
            Resources = binding,
            State = LabState.Errored,
            StateReason = erroredReason,
            LastTransitionAtUtc = DateTime.UtcNow,
        };
        ApiResponse<Lab> recoveryWrite = await WriteAsync(errored, cancellationToken).ConfigureAwait(false);

        string envelopeReason = recoveryWrite.Success
            ? erroredReason
            : $"{erroredReason} recovery manifest write failed, so GetAsync may still show Planning: {recoveryWrite.Error}.";

        return ApiResponse<Lab>.Fail(envelopeReason, kind: ApiErrorKind.OperationFailed, exception: publishException);
    }

    /// <inheritdoc/>
    public Task<ApiResponse<Lab>> StartAsync(string labId, CancellationToken cancellationToken = default)
        => WithLabLockAsync<Lab>(labId, (resolved, ct) => StartAsyncLocked(labId, ct), cancellationToken);

    private async Task<ApiResponse<Lab>> StartAsyncLocked(string labId, CancellationToken cancellationToken)
    {
        ApiResponse<Lab> loaded = await GetAsync(labId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success || loaded.Data is null) return loaded;
        Lab lab = loaded.Data;

        if (lab.State is not (LabState.Provisioned or LabState.Stopped))
            return ApiResponse<Lab>.Fail(
                $"lab.start.wrongState: Start requires Provisioned or Stopped (currently {lab.State}).",
                kind: ApiErrorKind.InvalidState);

        var owned = await GetBoundVmAsync(lab, allowMissing: false, cancellationToken).ConfigureAwait(false);
        if (!owned.Success) return ApiResponse<Lab>.FromFailure(owned);
        ApiResponse result = await backend.StartVmAsync(owned.Data, cancellationToken).ConfigureAwait(false);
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
    public Task<ApiResponse<Lab>> StopAsync(string labId, CancellationToken cancellationToken = default)
        => WithLabLockAsync<Lab>(labId, (resolved, ct) => StopAsyncLocked(labId, ct), cancellationToken);

    private async Task<ApiResponse<Lab>> StopAsyncLocked(string labId, CancellationToken cancellationToken)
    {
        ApiResponse<Lab> loaded = await GetAsync(labId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success || loaded.Data is null) return loaded;
        Lab lab = loaded.Data;

        if (lab.State != LabState.Running)
            return ApiResponse<Lab>.Fail(
                $"lab.stop.wrongState: Stop requires Running (currently {lab.State}).",
                kind: ApiErrorKind.InvalidState);

        var owned = await GetBoundVmAsync(lab, allowMissing: false, cancellationToken).ConfigureAwait(false);
        if (!owned.Success) return ApiResponse<Lab>.FromFailure(owned);
        ApiResponse result = await backend.StopVmAsync(owned.Data, cancellationToken).ConfigureAwait(false);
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
    public Task<ApiResponse<Lab>> DestroyAsync(string labId, LabConfirmation confirmation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(confirmation);
        if (!string.Equals(confirmation.Key, "destroy", StringComparison.Ordinal))
            return Task.FromResult(ApiResponse<Lab>.Fail(
                "lab.destroy.confirmationKey.required: DestroyAsync requires a LabConfirmation with Key='destroy'.",
                kind: ApiErrorKind.InvalidArgument));
        return WithLabLockAsync<Lab>(labId, (resolved, ct) => DestroyAsyncLocked(labId, ct), cancellationToken);
    }

    private async Task<ApiResponse<Lab>> DestroyAsyncLocked(string labId, CancellationToken cancellationToken)
    {
        ApiResponse<Lab> loaded = await GetAsync(labId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success || loaded.Data is null) return loaded;
        Lab lab = loaded.Data;

        // Idempotent: a second destroy on an already-Destroyed lab is a success.
        if (lab.State == LabState.Destroyed) return ApiResponse<Lab>.Ok(lab);

        // Resolve the owned workspace from the loaded lab's canonical id —
        // GetAsync has already bound the id to the manifest's LabId; use that
        // bound result (not the caller-supplied string) for the deletion
        // target.
        ApiResponse<ResolvedResearchPath> resolvedForDestroy = ResearchIdentity.ResolveLab(settings, lab.LabId);
        if (!resolvedForDestroy.Success || resolvedForDestroy.Data is null)
            return ApiResponse<Lab>.Fail(resolvedForDestroy.Error!, kind: resolvedForDestroy.ErrorKind, exception: resolvedForDestroy.Exception);

        // Best-effort teardown. A failure in any backend call is logged into
        // StateReason but does not stop the transition to Destroyed, because
        // the researcher's intent is unambiguous.
        List<string> failures = [];

        if (lab.Resources is null)
        {
            // A plan has no VM or disk to authorize. Leave the rest of the
            // workspace untouched when there is no live resource binding.
            return ApiResponse<Lab>.FromFailure(MissingBinding(lab.LabId));
        }
        else
        {
            var owned = await GetBoundVmAsync(lab, allowMissing: true, cancellationToken).ConfigureAwait(false);
            if (!owned.Success) return ApiResponse<Lab>.FromFailure(owned);

            ApiResponse vm = await backend.DestroyVmAsync(owned.Data, cancellationToken).ConfigureAwait(false);
            if (!vm.Success) return ApiResponse<Lab>.FromFailure(vm);

            var stillOwned = await GetBoundVmAsync(lab, allowMissing: true, cancellationToken).ConfigureAwait(false);
            if (!stillOwned.Success) return ApiResponse<Lab>.FromFailure(stillOwned);

            ApiResponse disk = await backend.DeleteDiskAsync(lab.DifferencingDiskPath, cancellationToken).ConfigureAwait(false);
            if (!disk.Success) return ApiResponse<Lab>.FromFailure(disk);
        }

        // Workspace folder — the lab's own directory. Does not touch the base image.
        string workspace = resolvedForDestroy.Data.OwnedFolder;
        try
        {
            ResearchPathProbe.Inspect(pathProbe, workspace);
            if (!await ExHyperV.Services.VmPurgeFileSafety.DeleteDirectoryTreeNoReparseAsync(workspace).ConfigureAwait(false))
                failures.Add("workspace delete: cleanup was refused.");
        }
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
        return await WriteAsync(destroyed, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<Lab>> GetAsync(string labId, CancellationToken cancellationToken = default)
    {
        ApiResponse<ResolvedResearchPath> resolved = ResearchIdentity.ResolveLab(settings, labId);
        if (!resolved.Success || resolved.Data is null)
            return ApiResponse<Lab>.Fail(resolved.Error!, kind: resolved.ErrorKind, exception: resolved.Exception);

        string manifestPath = Path.Combine(resolved.Data.OwnedFolder, ManifestFileName);
        try
        {
            if (ResearchPathProbe.Inspect(pathProbe, manifestPath) is not FileAttributes attributes ||
                (attributes & FileAttributes.Directory) != 0)
                return ApiResponse<Lab>.Fail($"lab.notFound: no manifest for labId '{resolved.Data.CanonicalId}'.",
                    kind: ApiErrorKind.NotFound);
            await using FileStream stream = new(manifestPath, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete);
            Lab? lab = await JsonSerializer.DeserializeAsync(stream, LabJsonContext.Default.Lab, cancellationToken).ConfigureAwait(false);
            if (lab is null)
                return ApiResponse<Lab>.Fail($"lab.manifest.null: manifest for '{resolved.Data.CanonicalId}' deserialised to null.",
                    kind: ApiErrorKind.InvalidArgument);
            // Ownership binding: refuse a planted manifest whose embedded id
            // does not match the resolved canonical id. NotFound surface
            // deliberately — enumeration must not reveal planted paths.
            if (!string.Equals(lab.LabId, resolved.Data.CanonicalId, StringComparison.Ordinal))
                return ApiResponse<Lab>.Fail(
                    ResearchIdentity.IdentityMismatchError("lab", resolved.Data.CanonicalId),
                    kind: ApiErrorKind.NotFound);
            // Resource-identity binding: the manifest's declared VM name and
            // differencing-disk path must match what Plan would have minted
            // for this canonical id. A planted manifest with another lab's
            // vmName/diskPath must not cause this lab's operations (Destroy,
            // Start, Stop, Checkpoint) to reach into another lab's resources.
            string ownedDiskPath = Path.Combine(resolved.Data.OwnedFolder, DifferencingDiskFileName);
            if (!string.Equals(lab.VmName, GetVmName(resolved.Data.CanonicalId), StringComparison.Ordinal) ||
                !string.Equals(lab.DifferencingDiskPath, ownedDiskPath, StringComparison.Ordinal))
                return ApiResponse<Lab>.Fail(
                    $"lab.resource.identityMismatch: VM or disk does not belong to lab '{resolved.Data.CanonicalId}'.",
                    kind: ApiErrorKind.NotFound);
            ResearchPathProbe.Inspect(pathProbe, ownedDiskPath);
            return ApiResponse<Lab>.Ok(lab);
        }
        catch (JsonException ex)
        {
            return ApiResponse<Lab>.Fail($"lab.manifest.malformed: {ex.Message}",
                kind: ApiErrorKind.InvalidArgument, exception: ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ApiResponse<Lab>.Fail("lab.manifest.accessDenied: could not safely read the lab manifest or disk path.",
                exception: ex, kind: ApiErrorKind.AccessDenied);
        }
    }

    /// <inheritdoc/>
    public Task<ApiResponse<LabCheckpoint>> CreateCheckpointAsync(string labId, string name,
        LabCheckpointKind kind = LabCheckpointKind.Standard, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            return Task.FromResult(ApiResponse<LabCheckpoint>.Fail(
                "lab.checkpoint.name.required: name must not be empty.",
                kind: ApiErrorKind.InvalidArgument));
        return WithLabLockAsync<LabCheckpoint>(labId,
            (resolved, ct) => CreateCheckpointAsyncLocked(labId, resolved.OwnedFolder, name, kind, ct), cancellationToken);
    }

    private async Task<ApiResponse<LabCheckpoint>> CreateCheckpointAsyncLocked(string labId, string reservationKey,
        string name, LabCheckpointKind kind, CancellationToken cancellationToken)
    {
        ApiResponse<Lab> loaded = await GetAsync(labId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success || loaded.Data is null) return ApiResponse<LabCheckpoint>.Fail(loaded.Error!, kind: loaded.ErrorKind);
        Lab lab = loaded.Data;

        if (lab.State is not (LabState.Provisioned or LabState.Running or LabState.Stopped))
            return ApiResponse<LabCheckpoint>.Fail(
                $"lab.checkpoint.wrongState: Checkpoint requires Provisioned, Running or Stopped (currently {lab.State}).",
                kind: ApiErrorKind.InvalidState);

        // R-06: Load a per-operation settings snapshot so overlay writes
        // since this service's construction reach the cap check without
        // a process restart. When no accessor was wired, this is a cheap
        // alias for the frozen settings.
        ApiResponse<ResearchSettings> snap = await LoadOperationSettingsAsync(cancellationToken).ConfigureAwait(false);
        if (!snap.Success || snap.Data is null)
            return ApiResponse<LabCheckpoint>.Fail(snap.Error!, kind: snap.ErrorKind, exception: snap.Exception);
        ResearchSettings operationSettings = snap.Data;

        // Enforce MaxCheckpointsPerLab before reaching the backend.
        var owned = await GetBoundVmAsync(lab, allowMissing: false, cancellationToken).ConfigureAwait(false);
        if (!owned.Success) return ApiResponse<LabCheckpoint>.FromFailure(owned);
        ApiResponse<IReadOnlyList<BackendCheckpoint>> existing = await backend.ListCheckpointsAsync(owned.Data, cancellationToken).ConfigureAwait(false);
        if (!existing.Success) return ApiResponse<LabCheckpoint>.Fail(
            $"lab.checkpoint.listFailed: {existing.Error}", kind: existing.ErrorKind);

        // R-09 ORACLE closure: cap accounting is (live count) + (count of
        // unresolved operation-specific reservations). The ledger is not
        // adjusted based on name or count drift — see the field comment
        // for why.
        var reservationsForLab = pendingCheckpointReservations.GetOrAdd(
            reservationKey,
            _ => new System.Collections.Concurrent.ConcurrentDictionary<Guid, PendingCheckpointReservation>());
        int pendingBefore = reservationsForLab.Count;
        int cap = operationSettings.Limits.MaxCheckpointsPerLab;
        int effectiveCount = existing.Data!.Count + pendingBefore;
        if (effectiveCount >= cap)
        {
            string detail = pendingBefore > 0
                ? $" (includes {pendingBefore} unresolved reservation{(pendingBefore == 1 ? "" : "s")} from a prior outcome-unknown create; capacity re-opens on service restart)"
                : string.Empty;
            return ApiResponse<LabCheckpoint>.Fail(
                $"lab.checkpoint.capReached: lab '{labId}' holds {effectiveCount}/{cap} checkpoints{detail}.",
                kind: ApiErrorKind.InvalidState);
        }

        if (existing.Data!.Any(c => string.Equals(c.Name, name, StringComparison.Ordinal)))
            return ApiResponse<LabCheckpoint>.Fail(
                $"lab.checkpoint.nameConflict: lab '{labId}' already has a checkpoint named '{name}'.",
                kind: ApiErrorKind.Conflict);

        // Establish the reservation BEFORE submission. On any outcome that
        // leaves us unable to conclude whether the submission landed — an
        // OutcomeUnknown response, a backend throw, or a failing reconcile
        // list — the reservation stays, and a later caller at the cap is
        // refused. A deterministic non-OutcomeUnknown failure releases
        // only THIS operation's reservation (the backend told us it did
        // not land).
        Guid operationId = Guid.NewGuid();
        reservationsForLab[operationId] = new PendingCheckpointReservation(operationId, name, DateTime.UtcNow);

        ApiResponse<Guid> create;
        try
        {
            create = await backend.CreateCheckpointAsync(owned.Data, name, kind, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Ambiguous outcome: we don't know if submission landed. Keep
            // the reservation and rethrow so the caller observes the
            // original exception.
            throw;
        }

        if (!create.Success)
        {
            if (create.ErrorKind != ApiErrorKind.OutcomeUnknown)
            {
                // Deterministic failure: backend told us the submission
                // did not land. Release THIS operation's reservation only.
                reservationsForLab.TryRemove(operationId, out _);
            }
            // OutcomeUnknown: keep reservation. Do NOT attempt name-based
            // reconciliation — an unrelated submission could have taken
            // that name, and attributing it to us would silently release
            // the reservation the cap check relies on.
            return ApiResponse<LabCheckpoint>.Fail(
                $"lab.checkpoint.createFailed: {create.Error}", kind: create.ErrorKind);
        }

        // Success: the backend returned a concrete Guid that only this
        // submission could have produced. Release THIS operation's
        // reservation.
        reservationsForLab.TryRemove(operationId, out _);

        // Read back the record so timestamp + parent are authoritative from Hyper-V.
        ApiResponse<IReadOnlyList<BackendCheckpoint>> after = await backend.ListCheckpointsAsync(owned.Data, cancellationToken).ConfigureAwait(false);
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

        var owned = await GetBoundVmAsync(lab, allowMissing: false, cancellationToken).ConfigureAwait(false);
        if (!owned.Success) return ApiResponse<IReadOnlyList<LabCheckpoint>>.FromFailure(owned);
        ApiResponse<IReadOnlyList<BackendCheckpoint>> result = await backend.ListCheckpointsAsync(owned.Data, cancellationToken).ConfigureAwait(false);
        if (!result.Success) return ApiResponse<IReadOnlyList<LabCheckpoint>>.Fail(
            $"lab.checkpoint.listFailed: {result.Error}", kind: result.ErrorKind);
        IReadOnlyList<LabCheckpoint> mapped = result.Data!
            .Select(c => new LabCheckpoint(c.Id, c.Name, c.CreatedAtUtc, c.ParentId, c.Kind)).ToList();
        return ApiResponse<IReadOnlyList<LabCheckpoint>>.Ok(mapped);
    }

    /// <inheritdoc/>
    public Task<ApiResponse<Lab>> RestoreCheckpointAsync(string labId, Guid checkpointId,
        LabConfirmation confirmation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(confirmation);
        if (!string.Equals(confirmation.Key, "restore", StringComparison.Ordinal))
            return Task.FromResult(ApiResponse<Lab>.Fail(
                "lab.checkpoint.restore.confirmationKey.required: RestoreCheckpointAsync requires a LabConfirmation with Key='restore'.",
                kind: ApiErrorKind.InvalidArgument));
        return WithLabLockAsync<Lab>(labId, (resolved, ct) => RestoreCheckpointAsyncLocked(labId, checkpointId, ct), cancellationToken);
    }

    private async Task<ApiResponse<Lab>> RestoreCheckpointAsyncLocked(string labId, Guid checkpointId, CancellationToken cancellationToken)
    {
        ApiResponse<Lab> loaded = await GetAsync(labId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success || loaded.Data is null) return loaded;
        Lab lab = loaded.Data;

        if (lab.State is not (LabState.Provisioned or LabState.Running or LabState.Stopped))
            return ApiResponse<Lab>.Fail(
                $"lab.checkpoint.restore.wrongState: Restore requires Provisioned, Running or Stopped (currently {lab.State}).",
                kind: ApiErrorKind.InvalidState);

        var owned = await GetBoundVmAsync(lab, allowMissing: false, cancellationToken).ConfigureAwait(false);
        if (!owned.Success) return ApiResponse<Lab>.FromFailure(owned);
        ApiResponse restore = await backend.RestoreCheckpointAsync(owned.Data, checkpointId, cancellationToken).ConfigureAwait(false);
        if (!restore.Success) return ApiResponse<Lab>.Fail(
            $"lab.checkpoint.restore.backendFailed: {restore.Error}", kind: restore.ErrorKind);

        return await WriteAsync(lab with
        {
            RestoredFromCheckpointId = checkpointId,
            LastTransitionAtUtc = DateTime.UtcNow,
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public Task<ApiResponse> DeleteCheckpointAsync(string labId, Guid checkpointId,
        LabConfirmation confirmation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(confirmation);
        if (!string.Equals(confirmation.Key, "deleteCheckpoint", StringComparison.Ordinal))
            return Task.FromResult(ApiResponse.Fail(
                "lab.checkpoint.delete.confirmationKey.required: DeleteCheckpointAsync requires a LabConfirmation with Key='deleteCheckpoint'.",
                kind: ApiErrorKind.InvalidArgument));
        return WithLabLockAsync(labId, (resolved, ct) => DeleteCheckpointAsyncLocked(labId, checkpointId, ct), cancellationToken);
    }

    private async Task<ApiResponse> DeleteCheckpointAsyncLocked(string labId, Guid checkpointId, CancellationToken cancellationToken)
    {
        ApiResponse<Lab> loaded = await GetAsync(labId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success || loaded.Data is null)
            return ApiResponse.Fail(loaded.Error!, kind: loaded.ErrorKind);
        Lab lab = loaded.Data;

        var owned = await GetBoundVmAsync(lab, allowMissing: false, cancellationToken).ConfigureAwait(false);
        if (!owned.Success) return ApiResponse.FromFailure(owned);
        ApiResponse result = await backend.DeleteCheckpointAsync(owned.Data, checkpointId, cancellationToken).ConfigureAwait(false);
        if (!result.Success) return ApiResponse.Fail(
            $"lab.checkpoint.delete.backendFailed: {result.Error}", kind: result.ErrorKind);
        return ApiResponse.Ok();
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> ListIds()
    {
        string root = Path.GetFullPath(settings.Paths.Workspaces);
        if (ResearchPathProbe.Inspect(pathProbe, root) is not FileAttributes attributes ||
            (attributes & FileAttributes.Directory) == 0) return [];

        List<string> ids = [];
        foreach (string dir in Directory.EnumerateDirectories(root))
        {
            string id = Path.GetFileName(dir);
            if (GetAsync(id).GetAwaiter().GetResult().Success)
                ids.Add(id);
        }
        ids.Sort(StringComparer.Ordinal);
        return ids;
    }

    private static string GetVmName(string labId) => $"ExHyperV-Research-{labId}";

    private static ApiResponse<Guid> MissingBinding(string labId) =>
        ApiResponse<Guid>.Fail($"lab.resource.identityMismatch: no verified resource binding for lab '{labId}'.",
            kind: ApiErrorKind.NotFound);

    private async Task<ApiResponse<Guid>> GetBoundVmAsync(Lab lab, bool allowMissing, CancellationToken cancellationToken)
    {
        if (lab.Resources is not { } resources || resources.VmId == Guid.Empty || string.IsNullOrWhiteSpace(resources.DiskIdentity))
            return MissingBinding(lab.LabId);

        ApiResponse verified = await backend.VerifyOwnershipAsync(lab, allowMissing, cancellationToken).ConfigureAwait(false);
        return verified.Success ? ApiResponse<Guid>.Ok(resources.VmId) : ApiResponse<Guid>.FromFailure(verified);
    }

    private async Task<ApiResponse<Lab>> WriteAsync(Lab lab, CancellationToken cancellationToken)
    {
        ApiResponse<ResolvedResearchPath> resolved = ResearchIdentity.ResolveLab(settings, lab.LabId);
        if (!resolved.Success || resolved.Data is null)
            return ApiResponse<Lab>.Fail(resolved.Error!, kind: resolved.ErrorKind, exception: resolved.Exception);

        try
        {
            string manifestPath = Path.Combine(resolved.Data.OwnedFolder, ManifestFileName);
            await AtomicResearchManifest.PublishAsync(manifestPath, lab, pathProbe, serialize, cancellationToken)
                .ConfigureAwait(false);
            return ApiResponse<Lab>.Ok(lab);
        }
        catch (Exception ex) when (ex is IOException or JsonException or NotSupportedException)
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
}
