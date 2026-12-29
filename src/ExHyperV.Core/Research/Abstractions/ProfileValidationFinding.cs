namespace ExHyperV.Research;

/// <summary>A single validator result with its resolved severity.</summary>
/// <param name="Code">
/// Dotted, stable rule code — e.g. <c>profile.baseImage.sha256.pattern</c>.
/// Stable across releases: UI toggles and policy files key off it.
/// </param>
/// <param name="Path">JSON Pointer to the offending node — e.g. <c>/baseImage/sha256</c>.</param>
/// <param name="Message">Human-readable message. Not localised in v0.1.</param>
/// <param name="Severity">
/// Final severity after the <see cref="SafetyPolicy"/> resolves the rule's
/// declared severity against any user override.
/// </param>
public sealed record ProfileValidationFinding(
    string Code,
    string Path,
    string Message,
    ValidationSeverity Severity = ValidationSeverity.Error);
