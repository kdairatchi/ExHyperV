using System.Collections.Generic;

namespace ExHyperV.Research;

/// <summary>
/// A <see cref="Profile"/> with all <see cref="Profile.Extends"/> composition
/// applied, carrying a stable canonical-JSON SHA-256 for reproducibility.
/// </summary>
/// <remarks>
/// The hash is computed over the composed JSON after property keys are sorted
/// with <see cref="System.StringComparer.Ordinal"/>, so byte-identical input
/// profiles produce byte-identical output across hosts. The hash is recorded
/// in each run's <c>run.json.resolvedProfileSha256</c>.
/// </remarks>
/// <param name="Profile">The merged profile after extends composition.</param>
/// <param name="Sha256">
/// Lowercase hex SHA-256 of the canonical JSON representation.
/// </param>
/// <param name="ExtendsChain">
/// Ids of every profile walked, root-first — e.g. for
/// <c>leaf extends middle extends root</c>, the list is
/// <c>[root, middle, leaf]</c>.
/// </param>
/// <param name="EffectiveSettings">
/// The settings that govern findings for this profile — the loaded globals
/// after the profile's own <see cref="Profile.Settings"/> overlay has been
/// applied via tighten-only composition. Null means "global settings apply
/// unchanged" (profile has no overlay, or was resolved with no overlay).
/// T13b-1's plan-time findings snapshot uses this.
/// </param>
public sealed record ResolvedProfile(
    Profile Profile,
    string Sha256,
    IReadOnlyList<string> ExtendsChain,
    ResearchSettings? EffectiveSettings = null);
