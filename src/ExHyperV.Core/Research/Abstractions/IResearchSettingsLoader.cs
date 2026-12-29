using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// Composes a <see cref="ResearchSettings"/> from the shipped defaults plus
/// any user overlay files that exist under <see cref="PathConfig"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Settings are authoritative at plan time, not at start time.</b>
/// The run service calls <c>LoadAsync</c> and passes the resulting
/// <see cref="ResearchSettings"/> into profile resolution and validation,
/// which produces the findings snapshotted on the run. Later edits to
/// overlay files do not retroactively change an in-flight run — the
/// snapshot pins what was in effect.
/// </para>
/// <para>
/// A file that cannot be parsed, has an unsupported schema version, or
/// attempts to override an invariant safety code is a hard failure. A silent
/// fallback to defaults would let a researcher think they'd changed a setting
/// they haven't.
/// </para>
/// </remarks>
public interface IResearchSettingsLoader
{
    /// <summary>
    /// Load and compose the current settings. Returns a <see cref="SettingsLoadResult"/>
    /// on success; fails with a dotted error code on hard failure.
    /// </summary>
    Task<ApiResponse<SettingsLoadResult>> LoadAsync(CancellationToken cancellationToken = default);
}
