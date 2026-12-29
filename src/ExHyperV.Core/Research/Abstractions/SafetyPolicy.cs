using System.Collections.Generic;

namespace ExHyperV.Research;

/// <summary>
/// User-configurable severity overrides for validator rules.
/// </summary>
/// <remarks>
/// <para>
/// The policy's <see cref="Overrides"/> map rule codes to a target
/// <see cref="ValidationSeverity"/>. If a code is present in the map, the
/// validator uses the mapped severity instead of the rule's declared default.
/// Policy overrides a rule in either direction — a researcher can downgrade
/// <c>Error</c> to <c>Warning</c> (opt into a risky configuration) or upgrade
/// <c>Preference</c> to <c>Error</c> (never miss a specific class of issue).
/// </para>
/// <para>
/// A small set of codes is <b>invariant</b>: the policy can never change
/// their severity. These are the identity rules (an id or an isolation mode
/// cannot be absent and still make sense), the sentinel hash gate (never
/// accidentally boot a lab from a researcher-supplied-but-unverified image),
/// and the schema migration contract. See <see cref="IsInvariant(string)"/>.
/// </para>
/// </remarks>
public sealed record SafetyPolicy(IReadOnlyDictionary<string, ValidationSeverity> Overrides)
{
    /// <summary>
    /// Shipped defaults — no overrides. Every rule produces its declared
    /// severity.
    /// </summary>
    public static SafetyPolicy Default { get; } = new(
        new Dictionary<string, ValidationSeverity>(System.StringComparer.Ordinal));

    private static readonly HashSet<string> InvariantCodes = new(System.StringComparer.Ordinal)
    {
        "profile.id.required",
        "profile.osFamily.required",
        "profile.isolation.mode.required",
        "profile.baseImage.sha256.pattern",
        "profile.schemaVersion.unsupported",
    };

    /// <summary>
    /// Returns <see langword="true"/> if <paramref name="code"/> cannot be
    /// downgraded by any policy. Intended for UI toggles that should render
    /// the gate as locked.
    /// </summary>
    public static bool IsInvariant(string code) => InvariantCodes.Contains(code);

    /// <summary>
    /// Resolve the final severity for <paramref name="code"/>. If the code is
    /// invariant, returns <see cref="ValidationSeverity.Error"/>. Otherwise,
    /// returns the override if present, else <paramref name="declared"/>.
    /// </summary>
    public ValidationSeverity GetSeverity(string code, ValidationSeverity declared)
    {
        if (InvariantCodes.Contains(code)) return ValidationSeverity.Error;
        return Overrides.TryGetValue(code, out ValidationSeverity sev) ? sev : declared;
    }
}
