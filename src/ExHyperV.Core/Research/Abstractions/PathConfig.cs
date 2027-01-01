using System;
using System.IO;

namespace ExHyperV.Research;

/// <summary>
/// Overridable filesystem locations for user overlays, lab workspaces, and
/// evidence. T1/T2 shipped these as hardcoded strings; <see cref="Default"/>
/// now derives them from <see cref="Environment.SpecialFolder.LocalApplicationData"/>.
/// </summary>
/// <param name="OverlayProfiles">Directory for user-overlay profile JSONs.</param>
/// <param name="OverlaySafetyPolicy">File that overlays the system safety policy.</param>
/// <param name="OverlayLimitPolicy">File that overlays the system limits.</param>
/// <param name="OverlayAllowedValues">File that overlays allowed enum values.</param>
/// <param name="OverlayPathConfig">File that overlays these paths (recursive — handled at load, not here).</param>
/// <param name="OverlayToolPacks">Directory for user tool packs (ticket for tool catalogue, not this slice).</param>
/// <param name="Workspaces">Root of per-lab workspaces: <c>&lt;Workspaces&gt;/&lt;labId&gt;/</c>.</param>
/// <param name="Evidence">Root of evidence bundles: <c>&lt;Evidence&gt;/&lt;runId&gt;/</c>.</param>
public sealed record PathConfig(
    string OverlayProfiles,
    string OverlaySafetyPolicy,
    string OverlayLimitPolicy,
    string OverlayAllowedValues,
    string OverlayPathConfig,
    string OverlayToolPacks,
    string Workspaces,
    string Evidence)
{
    // Declared BEFORE Default so that Default's constructor's init-only
    // property initializers observe the resolved path, not default(string) = null.
    private static readonly string DefaultBaseImages = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ExHyperV", "Research", "base-images");

    /// <summary>Shipped defaults rooted under <c>%LOCALAPPDATA%\ExHyperV\Research</c>.</summary>
    public static PathConfig Default { get; } = BuildDefault();

    /// <summary>
    /// Root directory for approved base images. R-05 bounds
    /// researcher-supplied base VHDX paths to this directory (or
    /// <see cref="ApprovedAlternativeBaseImages"/>, if configured) so
    /// a lab cannot parent its differencing disk off a workspace-local
    /// file belonging to another lab.
    /// </summary>
    public string BaseImages { get; init; } = DefaultBaseImages;

    /// <summary>
    /// Optional second approved root for researcher-supplied base
    /// images that cannot live under <see cref="BaseImages"/> — e.g.
    /// a read-only corpus mounted from a shared disk. When null, only
    /// <see cref="BaseImages"/> is accepted.
    /// </summary>
    public string? ApprovedAlternativeBaseImages { get; init; }

    private static PathConfig BuildDefault()
    {
        string root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ExHyperV", "Research");
        return new PathConfig(
            OverlayProfiles: Path.Combine(root, "profiles"),
            OverlaySafetyPolicy: Path.Combine(root, "safety-policy.json"),
            OverlayLimitPolicy: Path.Combine(root, "limit-policy.json"),
            OverlayAllowedValues: Path.Combine(root, "allowed-values.json"),
            OverlayPathConfig: Path.Combine(root, "path-config.json"),
            OverlayToolPacks: Path.Combine(root, "tool-packs"),
            Workspaces: Path.Combine(root, "labs"),
            Evidence: Path.Combine(root, "evidence"));
    }
}
