using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// Reads the current effective research settings at operation boundaries.
/// R-06: consumers that need to observe overlay changes without a process
/// restart depend on this instead of a frozen <see cref="ResearchSettings"/>.
/// </summary>
/// <remarks>
/// Each call returns a fresh snapshot — defaults composed with any valid
/// overlays currently on disk. A single consumer operation calls once at
/// its start and uses the returned snapshot for the duration, so a
/// mid-operation overlay write does not retroactively change a decision
/// already made for that operation. Load failures (malformed overlay,
/// invariant override detected after the fact) propagate as Fail; the
/// caller never silently falls back to <see cref="ResearchSettings.Default"/>.
/// </remarks>
internal interface IResearchSettingsAccessor
{
    /// <summary>Loads and returns the current effective settings snapshot.</summary>
    Task<ApiResponse<ResearchSettings>> GetCurrentAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// File-backed accessor that delegates to an <see cref="IResearchSettingsService"/>
/// for each call, so overlay writes landed since the last call are visible
/// on the next call.
/// </summary>
internal sealed class ResearchSettingsAccessor : IResearchSettingsAccessor
{
    private readonly IResearchSettingsService service;

    public ResearchSettingsAccessor(IResearchSettingsService service)
    {
        System.ArgumentNullException.ThrowIfNull(service);
        this.service = service;
    }

    public async Task<ApiResponse<ResearchSettings>> GetCurrentAsync(CancellationToken cancellationToken = default)
    {
        ApiResponse<SettingsLoadResult> result = await service.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (!result.Success || result.Data is null)
            return ApiResponse<ResearchSettings>.Fail(result.Error!, kind: result.ErrorKind, exception: result.Exception);
        return ApiResponse<ResearchSettings>.Ok(result.Data.Settings);
    }
}
