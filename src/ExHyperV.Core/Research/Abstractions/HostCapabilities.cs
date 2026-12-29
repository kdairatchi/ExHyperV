namespace ExHyperV.Research;

/// <summary>
/// Host-facing capability snapshot consumed by the preflight service.
/// </summary>
/// <remarks>
/// The preflight service is deliberately decoupled from live Hyper-V queries:
/// the caller gathers a <see cref="HostCapabilities"/> (from the existing
/// <c>Services.HyperVEnvironmentInspector</c> or any future equivalent) and
/// hands it to <see cref="IResearchPreflightService.RunAsync"/>. Keeps the
/// preflight service pure and trivially testable.
/// <para>
/// Sentinel: pass <c>-1</c> for any numeric field whose measurement was
/// inconclusive. Preflight is fail-closed — a <c>-1</c> is reported as an
/// Error, never silently glossed over.
/// </para>
/// </remarks>
/// <param name="HyperVAvailable">Hyper-V management surface is reachable on this host.</param>
/// <param name="CheckpointsAvailable">
/// Hyper-V VM checkpoint feature is available (will be required by ticket 14
/// when a profile opts into <c>checkpoints.enabled</c>).
/// </param>
/// <param name="FreeMemoryMiB">
/// Host RAM currently free, in MiB. Pass <c>-1</c> for "could not measure".
/// </param>
/// <param name="FreeDiskBytes">
/// Bytes free on the drive that will hold the lab's differencing disk.
/// Pass <c>-1</c> for "could not measure".
/// </param>
public sealed record HostCapabilities(
    bool HyperVAvailable,
    bool CheckpointsAvailable,
    long FreeMemoryMiB,
    long FreeDiskBytes);
