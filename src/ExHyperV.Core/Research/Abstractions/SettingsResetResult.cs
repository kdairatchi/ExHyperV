using System.Collections.Generic;

namespace ExHyperV.Research;

/// <summary>Outcome of <c>IResearchSettingsService.ResetAsync</c>.</summary>
/// <param name="Deleted">Absolute paths of overlay files that were actually removed by this call.</param>
/// <param name="AlreadyAbsent">Absolute paths the loader checks but which were already absent before this call.</param>
public sealed record SettingsResetResult(
    IReadOnlyList<string> Deleted,
    IReadOnlyList<string> AlreadyAbsent);
