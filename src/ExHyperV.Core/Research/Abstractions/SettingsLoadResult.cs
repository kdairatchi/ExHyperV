using System.Collections.Generic;

namespace ExHyperV.Research;

/// <summary>
/// Outcome of a settings-overlay load: the composed <see cref="ResearchSettings"/>
/// to use for the next plan, which overlay files were seen and how they
/// resolved, and any non-fatal issues that were logged rather than treated as
/// hard failures.
/// </summary>
/// <remarks>
/// A hard failure — a parse error, an unsupported schema version, an attempt
/// to override an invariant safety code — comes back as an <c>ApiResponse.Fail</c>
/// at the loader call site, not here. This record only carries successful
/// loads. The sentinel-rule discipline: "settings file that can't be parsed"
/// is never the same as "no settings file exists."
/// </remarks>
/// <param name="Settings">The composed settings — defaults with any valid overlays applied.</param>
/// <param name="Files">Per-overlay-file resolution: whether each was absent, loaded or had issues.</param>
/// <param name="Issues">Non-fatal issues collected across all files.</param>
public sealed record SettingsLoadResult(
    ResearchSettings Settings,
    IReadOnlyList<SettingsFileStatus> Files,
    IReadOnlyList<SettingsValidationIssue> Issues);

/// <summary>Per-overlay-file resolution report.</summary>
/// <param name="Path">Absolute path the loader looked at.</param>
/// <param name="State">Final state of this file.</param>
public sealed record SettingsFileStatus(
    string Path,
    SettingsFileState State);

/// <summary>Resolution state of one overlay file.</summary>
public enum SettingsFileState
{
    /// <summary>File not present on disk; loader used defaults for this policy.</summary>
    Absent,
    /// <summary>File was read, parsed, and merged in full.</summary>
    Applied,
    /// <summary>File was read and parsed but at least one override was skipped (see <see cref="SettingsLoadResult.Issues"/>).</summary>
    AppliedWithIssues,
}

/// <summary>
/// A non-fatal issue the loader encountered — e.g. an unknown severity string
/// in <c>safety-policy.json</c> — which was skipped rather than producing a
/// hard failure. The loader never silently falls back to defaults: either a
/// file applies cleanly, applies with issues the caller can surface, or the
/// whole load fails.
/// </summary>
/// <param name="FilePath">Absolute path of the overlay file this issue came from.</param>
/// <param name="Pointer">JSON pointer-like path within the file, e.g. <c>/overrides/some.code</c>.</param>
/// <param name="Message">Human-readable description of the issue.</param>
public sealed record SettingsValidationIssue(
    string FilePath,
    string Pointer,
    string Message);
