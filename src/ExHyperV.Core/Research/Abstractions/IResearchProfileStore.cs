using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>Reads, validates and resolves research profiles.</summary>
/// <remarks>
/// v0.1 only exposes built-in profiles embedded in the Core assembly.
/// User overlays from <c>%LOCALAPPDATA%\ExHyperV\Research\profiles\</c>
/// are resolved in ticket T2 (profile resolver) and added here then.
/// </remarks>
public interface IResearchProfileStore
{
    /// <summary>Lists the IDs of every built-in profile available in the current assembly.</summary>
    IReadOnlyList<string> ListIds();

    /// <summary>Loads and validates a built-in profile by ID.</summary>
    /// <returns>Success with the profile when valid, failure with a dotted code otherwise.</returns>
    Task<ApiResponse<Profile>> GetAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Loads and validates a profile from any JSON source.</summary>
    /// <remarks>The caller owns the stream and should dispose it.</remarks>
    Task<ApiResponse<Profile>> LoadAsync(Stream source, CancellationToken cancellationToken = default);

    /// <summary>
    /// Loads a profile's raw JSON by ID, without running validation.
    /// </summary>
    /// <remarks>
    /// Used by <see cref="ProfileResolver"/> to walk <c>extends</c> chains:
    /// intermediate profiles may be legitimately incomplete on their own
    /// (e.g. a base that sets sensible defaults without a <c>baseImage</c>),
    /// and only the composed leaf is required to pass validation.
    /// </remarks>
    Task<ApiResponse<JsonObject>> LoadRawAsync(string id, CancellationToken cancellationToken = default);

    /// <summary>Re-runs validation over a previously loaded profile with system defaults.</summary>
    ApiResponse<Profile> Validate(Profile profile);

    /// <summary>
    /// Re-runs validation with an explicit <see cref="ResearchSettings"/>.
    /// Only Error-severity findings fail the response.
    /// </summary>
    ApiResponse<Profile> Validate(Profile profile, ResearchSettings settings);

    /// <summary>
    /// Returns every finding — Error, Warning and Preference — the validator
    /// produces under <paramref name="settings"/>. Callers that render a UI
    /// (toggles, warning sheets) consume this instead of the single-result
    /// <c>Validate</c> overloads.
    /// </summary>
    IReadOnlyList<ProfileValidationFinding> ValidateAll(Profile profile, ResearchSettings? settings = null);
}
