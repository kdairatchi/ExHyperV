using System.Collections.Generic;

namespace ExHyperV.Research;

/// <summary>
/// On-disk shape of <c>safety-policy.json</c>. The file is optional; its
/// absence means "use shipped defaults." Its presence must be a valid
/// well-formed document (see <see cref="ResearchSettingsLoader"/>'s hard-fail
/// rules) — a silent fallback to defaults on parse failure would hide a
/// researcher's config mistake.
/// </summary>
/// <param name="SchemaVersion">
/// Pins the file format. Must equal <see cref="ExpectedSchemaVersion"/> if present.
/// Absent is accepted (treated as the current schema) for v0.1 pre-release
/// manifests, but a hard check lands as soon as v0.1 ships.
/// </param>
/// <param name="Overrides">
/// Map of rule code to its new severity, serialised as the string name of
/// <see cref="ValidationSeverity"/>. Empty or absent means no overrides.
/// </param>
internal sealed record SafetyPolicyFile(
    string? SchemaVersion,
    IReadOnlyDictionary<string, string>? Overrides)
{
    /// <summary>The only schema version v0.1 recognises for <c>safety-policy.json</c>.</summary>
    public const string ExpectedSchemaVersion = "0.1.0";
}
