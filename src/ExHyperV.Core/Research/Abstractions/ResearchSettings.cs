namespace ExHyperV.Research;

/// <summary>
/// The full settings surface — four orthogonal knobs that together subsume
/// every hardcoded constant T1 and T2 introduced.
/// </summary>
/// <remarks>
/// <para>
/// <b>Not run-side yet.</b> Acknowledgements for <see cref="ValidationSeverity.Warning"/>
/// findings live on a <i>run</i>, which ticket 05 creates. T13b wires those in
/// once T05 is merged — see the sequencing note in <c>issues/13-togglable-gates-with-warnings.md</c>.
/// </para>
/// <para>
/// <b>Ordering.</b> This record is the composite shape; precedence between
/// layers (system default → user → per-profile → per-run) is resolved by the
/// loader, which is also deferred to T13b.
/// </para>
/// </remarks>
/// <param name="Safety">Per-rule severity overrides.</param>
/// <param name="Limits">Numeric bounds (vCPU, memory, disk, retention, extends depth).</param>
/// <param name="Enums">Allowed-member sets for each string enum in the profile schema.</param>
/// <param name="Paths">Filesystem locations for overlays, workspaces, and evidence.</param>
public sealed record ResearchSettings(
    SafetyPolicy Safety,
    LimitPolicy Limits,
    AllowedValues Enums,
    PathConfig Paths)
{
    /// <summary>Shipped defaults for every category.</summary>
    public static ResearchSettings Default { get; } = new(
        Safety: SafetyPolicy.Default,
        Limits: LimitPolicy.Default,
        Enums: AllowedValues.Default,
        Paths: PathConfig.Default);
}
