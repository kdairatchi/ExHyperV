using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// User-facing settings service: read the effective settings, write overlay
/// changes, or reset back to shipped defaults. The tool surface (MCP, CLI,
/// App UI) composes against this interface instead of the loader directly,
/// so write-side validation and reset semantics stay in Core rather than
/// drifting per transport.
/// </summary>
/// <remarks>
/// <para>
/// Writes are per-dimension partial diffs. A single call to
/// <see cref="SetSafetyOverrideAsync"/> adds or replaces one override;
/// <see cref="RemoveSafetyOverrideAsync"/> deletes one. The same
/// loader-validation pipeline (schema, invariants, severity parse) runs on
/// the merged result before writing, so a settings change that would fail
/// to load is refused at write time.
/// </para>
/// <para>
/// <see cref="ResetAsync"/> removes the overlay files; the loader's
/// <see cref="SettingsFileState.Absent"/> state then returns shipped
/// defaults.
/// </para>
/// </remarks>
public interface IResearchSettingsService
{
    /// <summary>Load the current effective settings with provenance.</summary>
    Task<ApiResponse<SettingsLoadResult>> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Add or replace a safety-policy override for <paramref name="code"/>. The merged
    /// result is validated through the loader pipeline before writing.
    /// </summary>
    Task<ApiResponse<SettingsLoadResult>> SetSafetyOverrideAsync(string code, ValidationSeverity severity, CancellationToken cancellationToken = default);

    /// <summary>
    /// Remove a safety-policy override for <paramref name="code"/>. Idempotent — if the
    /// override is not present the call succeeds without writing.
    /// </summary>
    Task<ApiResponse<SettingsLoadResult>> RemoveSafetyOverrideAsync(string code, CancellationToken cancellationToken = default);

    /// <summary>
    /// Replace the allowed-values list for one enum (e.g. <c>osFamily</c>). Must leave
    /// every shipped-profile-required value in place (<c>settings.allowedValues.builtInDependency</c>).
    /// </summary>
    Task<ApiResponse<SettingsLoadResult>> SetAllowedValuesAsync(string enumName, IReadOnlyList<string> values, CancellationToken cancellationToken = default);

    /// <summary>
    /// Delete every overlay file (safety/limits/allowed), returning which were
    /// present and which were already absent. No confirmation is required —
    /// configuration is trivially recreatable — but the returned paths let
    /// the caller surface what changed.
    /// </summary>
    Task<ApiResponse<SettingsResetResult>> ResetAsync(CancellationToken cancellationToken = default);
}
