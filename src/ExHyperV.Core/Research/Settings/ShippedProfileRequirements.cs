using System.Collections.Generic;

namespace ExHyperV.Research;

/// <summary>
/// The minimal set of <see cref="AllowedValues"/> entries that shipped built-in
/// profiles depend on. Removing any of these via <c>allowed-values.json</c> is
/// a hard failure — otherwise the built-in profile would silently fail
/// validation at load time with a confusing error.
/// </summary>
/// <remarks>
/// <para>
/// This table is maintained by hand. When a built-in profile under
/// <c>research/profiles/</c> starts depending on a new enum value, add a row
/// here. A follow-up ticket can replace the static table with a scan of the
/// shipped profiles directory; for now the static form is simplest and
/// trivially testable.
/// </para>
/// <para>
/// Keys use the enum name exactly as it appears in <see cref="AllowedValuesFile.Allowed"/>:
/// <c>osFamily</c>, <c>isolationMode</c>, <c>confirmations</c>, <c>stepType</c>,
/// <c>toolSide</c>.
/// </para>
/// </remarks>
internal static class ShippedProfileRequirements
{
    /// <summary>
    /// Map of (enum name, shipped value) → built-in profile id that would fail
    /// validation if the value were removed.
    /// </summary>
    public static IReadOnlyDictionary<(string EnumName, string Value), string> ProfileThatRequires { get; }
        = new Dictionary<(string, string), string>
        {
            [("osFamily", "windows")] = "windows-binary-triage",
            [("isolationMode", "offline")] = "windows-binary-triage",
            [("isolationMode", "networked")] = "windows-binary-triage-networked",
            [("confirmations", "start")] = "windows-binary-triage",
            [("confirmations", "destroy")] = "windows-binary-triage",
            [("confirmations", "network")] = "windows-binary-triage-networked",
        };

    /// <summary>
    /// Is <paramref name="value"/> required by a shipped profile under
    /// <paramref name="enumName"/>? If so, <paramref name="profileId"/> names the
    /// affected profile.
    /// </summary>
    public static bool TryGetRequiringProfile(string enumName, string value, out string profileId)
    {
        if (ProfileThatRequires.TryGetValue((enumName, value), out string? id))
        {
            profileId = id;
            return true;
        }
        profileId = string.Empty;
        return false;
    }
}
