using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// Default <see cref="IResearchPreflightService"/>. Pure over its inputs:
/// no live Hyper-V or WMI queries. Caller gathers <see cref="HostCapabilities"/>
/// from the existing host inspector and hands it in.
/// </summary>
public sealed class ResearchPreflightService : IResearchPreflightService
{
    /// <summary>
    /// How many MiB above the profile's requirement count as "tight" rather than
    /// "ok". Below the requirement is Error; between requirement and requirement
    /// + this margin is Warning; above is Preference.
    /// </summary>
    public const long MemoryTightMarginMiB = 1024;

    /// <summary>Headroom in bytes above the profile's required disk size that counts as "ok".</summary>
    public const long DiskTightMarginBytes = 5L * 1024 * 1024 * 1024; // 5 GiB

    /// <inheritdoc/>
    public Task<ApiResponse<PreflightResult>> RunAsync(
        ResolvedProfile resolved,
        PreflightContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        return Task.FromResult(ApiResponse<PreflightResult>.Ok(
            Evaluate(resolved.Profile.Resources.MemoryMiB, resolved.Profile.Resources.DiskGiB, context)));
    }

    internal static PreflightResult Evaluate(int memoryMiB, int diskGiB, PreflightContext context)
    {
        List<PreflightCheck> checks = [];

        CheckHyperVAvailable(context.Host, checks);
        CheckBaseImage(context.BaseImagePath, checks);
        CheckMemoryHeadroom(memoryMiB, context.Host, checks);
        CheckDiskHeadroom(diskGiB, context.Host, checks);
        CheckCheckpointsAvailable(context.Host, checks);

        return new PreflightResult(checks);
    }

    private static void CheckHyperVAvailable(HostCapabilities host, List<PreflightCheck> checks)
    {
        if (host.HyperVAvailable)
        {
            checks.Add(new PreflightCheck("probe.hyperv.available", ValidationSeverity.Preference,
                "Hyper-V management surface is reachable.", Measured: "available"));
            return;
        }
        checks.Add(new PreflightCheck("probe.hyperv.unavailable", ValidationSeverity.Error,
            "Hyper-V is not available on this host. Enable the Hyper-V role (Windows features) or run on a machine where it is already enabled."));
    }

    private static void CheckBaseImage(string baseImagePath, List<PreflightCheck> checks)
    {
        if (string.IsNullOrWhiteSpace(baseImagePath))
        {
            checks.Add(new PreflightCheck("probe.baseImage.path.absent", ValidationSeverity.Error,
                "No base image path was supplied. The profile's baseImage.{id,version,sha256} records identity, but the actual VHDX path must be provided at preflight time."));
            return;
        }
        if (!File.Exists(baseImagePath))
        {
            checks.Add(new PreflightCheck("probe.baseImage.path.missing", ValidationSeverity.Error,
                $"Base image path does not exist: {baseImagePath}"));
            return;
        }
        long size;
        try
        {
            using FileStream stream = File.OpenRead(baseImagePath);
            _ = stream.ReadByte(); // force an actual access check beyond existence
            size = stream.Length;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            checks.Add(new PreflightCheck("probe.baseImage.readable.failed", ValidationSeverity.Error,
                $"Base image could not be opened for reading: {ex.Message}"));
            return;
        }
        checks.Add(new PreflightCheck("probe.baseImage.readable", ValidationSeverity.Preference,
            "Base image is readable.", Measured: $"{size} bytes"));
    }

    private static void CheckMemoryHeadroom(int memoryMiB, HostCapabilities host, List<PreflightCheck> checks)
    {
        long required = memoryMiB;
        if (host.FreeMemoryMiB < 0)
        {
            checks.Add(new PreflightCheck("probe.resources.memory.inconclusive", ValidationSeverity.Error,
                "Could not measure host free memory. Preflight is fail-closed — fix the measurement before starting a run."));
            return;
        }
        string measured = $"{host.FreeMemoryMiB} / {required} MiB";
        if (host.FreeMemoryMiB < required)
        {
            checks.Add(new PreflightCheck("probe.resources.memory.insufficient", ValidationSeverity.Error,
                $"Profile requires {required} MiB but host has only {host.FreeMemoryMiB} MiB free.",
                Measured: measured));
            return;
        }
        if (host.FreeMemoryMiB < required + MemoryTightMarginMiB)
        {
            checks.Add(new PreflightCheck("probe.resources.memory.tight", ValidationSeverity.Warning,
                $"Host memory headroom is tight ({host.FreeMemoryMiB} MiB free, profile needs {required} MiB; margin is under {MemoryTightMarginMiB} MiB).",
                Measured: measured));
            return;
        }
        checks.Add(new PreflightCheck("probe.resources.memory.ok", ValidationSeverity.Preference,
            "Host memory headroom is sufficient.", Measured: measured));
    }

    private static void CheckDiskHeadroom(int diskGiB, HostCapabilities host, List<PreflightCheck> checks)
    {
        long requiredBytes = (long)diskGiB * 1024 * 1024 * 1024;
        if (host.FreeDiskBytes < 0)
        {
            checks.Add(new PreflightCheck("probe.resources.disk.inconclusive", ValidationSeverity.Error,
                "Could not measure host free disk space."));
            return;
        }
        string measured = $"{host.FreeDiskBytes} / {requiredBytes} bytes";
        if (host.FreeDiskBytes < requiredBytes)
        {
            checks.Add(new PreflightCheck("probe.resources.disk.insufficient", ValidationSeverity.Error,
                $"Profile requires {diskGiB} GiB but host has only {host.FreeDiskBytes / (1024 * 1024 * 1024)} GiB free on the workspace drive.",
                Measured: measured));
            return;
        }
        if (host.FreeDiskBytes < requiredBytes + DiskTightMarginBytes)
        {
            checks.Add(new PreflightCheck("probe.resources.disk.tight", ValidationSeverity.Warning,
                $"Host disk headroom is tight (margin under {DiskTightMarginBytes / (1024 * 1024 * 1024)} GiB above the profile's requirement).",
                Measured: measured));
            return;
        }
        checks.Add(new PreflightCheck("probe.resources.disk.ok", ValidationSeverity.Preference,
            "Host disk headroom is sufficient.", Measured: measured));
    }

    private static void CheckCheckpointsAvailable(HostCapabilities host, List<PreflightCheck> checks)
    {
        // Preference-tier: ticket 14 adds the profile.checkpoints block. Until
        // then, an absent checkpoint feature is advisory, not a blocker.
        checks.Add(host.CheckpointsAvailable
            ? new PreflightCheck("probe.checkpoints.available", ValidationSeverity.Preference,
                "Hyper-V VM checkpoint feature is available.", Measured: "available")
            : new PreflightCheck("probe.checkpoints.unavailable", ValidationSeverity.Preference,
                "Hyper-V VM checkpoint feature is not available on this host. Ticket 14's save/restore workflow will be disabled."));
    }
}
