namespace ExHyperV.Research;

/// <summary>Severity of a <see cref="ProfileValidationFinding"/>.</summary>
/// <remarks>
/// A <see cref="SafetyPolicy"/> can downgrade or upgrade most findings; a short
/// list of invariants (see <see cref="SafetyPolicy.IsInvariant"/>) always
/// resolves to <see cref="Error"/> regardless of policy.
/// </remarks>
public enum ValidationSeverity
{
    /// <summary>Blocks profile load unless the policy downgrades it.</summary>
    Error,

    /// <summary>
    /// Surfaces but does not block load; a run-start acknowledgement
    /// (ticket 13b, after T05 lands) will be required to proceed.
    /// </summary>
    Warning,

    /// <summary>Advisory only; does not block and does not require acknowledgement.</summary>
    Preference,

    /// <summary>Not evaluated. The rule is silent.</summary>
    Skipped,
}
