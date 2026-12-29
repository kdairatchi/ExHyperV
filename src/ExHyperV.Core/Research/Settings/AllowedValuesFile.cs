using System.Collections.Generic;

namespace ExHyperV.Research;

/// <summary>
/// On-disk shape of <c>allowed-values.json</c>. Each enum field replaces the
/// shipped list in full (not a delta) when present. A missing field keeps the
/// shipped default; an empty list is a hard failure.
/// </summary>
/// <remarks>
/// Hard-fail rules in <see cref="ResearchSettingsLoader"/>:
/// <list type="bullet">
/// <item>any enum list empty → <c>settings.allowedValues.&lt;field&gt;.empty</c>;</item>
/// <item>any override removes a value a shipped profile declares → <c>settings.allowedValues.builtInDependency</c>
/// (names the affected profile; see <see cref="ShippedProfileRequirements"/>);</item>
/// <item>schemaVersion mismatch → <c>settings.allowedValues.schemaVersion.unsupported</c>;</item>
/// <item>unparseable file → <c>settings.allowedValues.parse.failed</c>.</item>
/// </list>
/// Unknown enum keys (e.g. a typo like <c>osFaimly</c>) are soft issues, not
/// hard failures — the pointer tells the researcher which key was ignored.
/// </remarks>
internal sealed record AllowedValuesFile(
    string? SchemaVersion,
    IReadOnlyDictionary<string, IReadOnlyList<string>>? Allowed)
{
    /// <summary>The only schema version v0.1 recognises for <c>allowed-values.json</c>.</summary>
    public const string ExpectedSchemaVersion = "0.1.0";
}
