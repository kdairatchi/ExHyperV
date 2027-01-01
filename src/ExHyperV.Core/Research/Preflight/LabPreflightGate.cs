using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Services;
using ExHyperV.Tools;

namespace ExHyperV.Research;

internal sealed record LabPreflightRequest(
    string LabId, string PlanFingerprint, string Workspace, string BaseImagePath,
    int Vcpu, int MemoryMiB, int DiskGiB);

internal sealed record LabHostFacts(
    LabPreflightRequest Request, string HostName, DateTimeOffset MeasuredAt, HostCapabilities Capabilities);

internal sealed partial class LabPreflightGate
{
    // Facts are gathered for each admission and expire before provisioning.
    private static readonly TimeSpan FactLifetime = TimeSpan.FromSeconds(30);
    private readonly TimeProvider clock;
    private readonly Func<LabPreflightRequest, CancellationToken, Task<LabHostFacts?>> readFacts;

    internal LabPreflightGate(
        TimeProvider? clock = null,
        Func<LabPreflightRequest, CancellationToken, Task<LabHostFacts?>>? readFacts = null)
    {
        this.clock = clock ?? TimeProvider.System;
        this.readFacts = readFacts ?? ReadLocalFactsAsync;
    }

    internal async Task<ApiResponse<LabHostFacts>> AdmitAsync(Lab lab, string workspace, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (lab.DiskGiB is not > 0 || lab.Vcpu <= 0 || lab.MemoryMiB <= 0 || !Path.IsPathFullyQualified(lab.BaseImagePath))
            return ApiResponse<LabHostFacts>.Fail(
                "lab.preflight.missing: the plan lacks pinned provisioning inputs. Plan the lab again.",
                kind: ApiErrorKind.InvalidState);

        byte[] plan = JsonSerializer.SerializeToUtf8Bytes(lab, LabJsonContext.Default.Lab);
        var request = new LabPreflightRequest(
            lab.LabId, Convert.ToHexString(SHA256.HashData(plan)), workspace,
            lab.BaseImagePath, lab.Vcpu, lab.MemoryMiB, lab.DiskGiB.Value);

        LabHostFacts? facts;
        try
        {
            facts = await readFacts(request, cancellationToken).WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            return ApiResponse<LabHostFacts>.Fail(
                "lab.preflight.unavailable: the server could not measure the required host facts.",
                kind: ApiErrorKind.OperationFailed, exception: ex);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (facts is null || facts.Capabilities is null)
            return ApiResponse<LabHostFacts>.Fail(
                "lab.preflight.missing: the server returned no host facts.",
                kind: ApiErrorKind.InvalidState);
        if (facts.Request != request || !string.Equals(facts.HostName, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            return ApiResponse<LabHostFacts>.Fail(
                "lab.preflight.mismatch: host facts do not match the current lab plan and host.",
                kind: ApiErrorKind.InvalidState);

        ApiResponse validity = CheckFreshness(facts);
        if (!validity.Success) return ApiResponse<LabHostFacts>.FromFailure(validity);

        var context = new PreflightContext(request.BaseImagePath, facts.Capabilities);
        PreflightResult preflight = ResearchPreflightService.Evaluate(request.MemoryMiB, request.DiskGiB, context);
        cancellationToken.ThrowIfCancellationRequested();
        if (preflight.HasBlockingErrors)
            return ApiResponse<LabHostFacts>.Fail(
                $"lab.preflight.blocking: {string.Join(", ", preflight.Checks.Where(c => c.Severity == ValidationSeverity.Error).Select(c => c.Id))}.",
                kind: ApiErrorKind.InvalidState);

        return ApiResponse<LabHostFacts>.Ok(facts);
    }

    internal ApiResponse CheckFreshness(LabHostFacts facts)
    {
        TimeSpan age = clock.GetUtcNow() - facts.MeasuredAt;
        return facts.MeasuredAt == default || age < TimeSpan.Zero || age >= FactLifetime
            ? ApiResponse.Fail("lab.preflight.stale: host facts have an invalid or expired measurement time.",
                kind: ApiErrorKind.InvalidState)
            : ApiResponse.Ok();
    }

    private async Task<LabHostFacts?> ReadLocalFactsAsync(LabPreflightRequest request, CancellationToken cancellationToken)
    {
        DateTimeOffset measuredAt = clock.GetUtcNow();
        var hyperV = await HyperVHostService.GetFreshDiagnosticsAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        long memory = HostSystemInfoService.TryReadHostMemoryMiB()?.AvailableMiB ?? -1;
        // Query the directory itself so mounted volumes and per-user quotas are respected.
        string workspace = Path.EndsInDirectorySeparator(request.Workspace)
            ? request.Workspace
            : request.Workspace + Path.DirectorySeparatorChar;
        long disk = GetDiskFreeSpaceEx(workspace, out ulong available, out _, out _) && available <= long.MaxValue
            ? (long)available
            : -1;
        return new LabHostFacts(request, Environment.MachineName, measuredAt,
            new HostCapabilities(hyperV.IsReady, CheckpointsAvailable: false, memory, disk));
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetDiskFreeSpaceEx(string directory, out ulong available, out ulong total, out ulong free);
}
