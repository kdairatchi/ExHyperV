namespace ExHyperV.Research;

/// <summary>A single preflight probe result.</summary>
/// <remarks>
/// Deliberately distinct from <see cref="ProfileValidationFinding"/>: a profile
/// finding points at JSON in the profile itself and is fixed by editing the
/// profile; a preflight check points at the host or the researcher-supplied
/// VHDX and is fixed by changing the environment.
/// <para>
/// Severity reuses <see cref="ValidationSeverity"/> (ADR-boundary — the three
/// tiers Error / Warning / Preference map cleanly onto probes too). <c>Skipped</c>
/// is permitted but should be rare: preflight is <b>fail-closed</b>, so a probe
/// that cannot measure its value returns Error, not Skipped.
/// </para>
/// </remarks>
/// <param name="Id">Dotted probe id — e.g. <c>probe.resources.memory.insufficient</c>.</param>
/// <param name="Severity">Error blocks run start; Warning surfaces; Preference is advisory only.</param>
/// <param name="Message">Human-readable description.</param>
/// <param name="Measured">
/// Optional measurement string, e.g. <c>"4096 / 8192 MiB"</c>. Never null for
/// probes that produced a value; <c>null</c> only when the probe is a plain
/// absence check (path missing, Hyper-V not present).
/// </param>
public sealed record PreflightCheck(
    string Id,
    ValidationSeverity Severity,
    string Message,
    string? Measured = null);
