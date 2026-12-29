using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// Runs host and base-image probes for a <see cref="ResolvedProfile"/>.
/// </summary>
/// <remarks>
/// <b>Fail-closed.</b> Every probe that can't answer returns
/// <see cref="ValidationSeverity.Error"/>. A silent pass on a probe that
/// never measured is the same class of bug as a profile that silently
/// validates with a <c>REPLACE_ME</c> hash.
/// </remarks>
public interface IResearchPreflightService
{
    /// <summary>Run every probe and return the aggregate result.</summary>
    Task<ApiResponse<PreflightResult>> RunAsync(
        ResolvedProfile resolved,
        PreflightContext context,
        CancellationToken cancellationToken = default);
}
