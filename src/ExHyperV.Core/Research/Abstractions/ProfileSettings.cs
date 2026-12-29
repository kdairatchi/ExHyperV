using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ExHyperV.Research;

/// <summary>
/// Optional per-profile tightening overlay on top of the loaded global
/// <see cref="ResearchSettings"/>.
/// </summary>
/// <remarks>
/// <para>
/// A profile with a <see cref="ProfileSettings"/> block is a schema-v0.1.1
/// profile. A v0.1.0 profile cannot carry this block.
/// </para>
/// <para>
/// <b>Tighten-only invariant.</b> A profile may only make rules <i>stricter</i>,
/// never looser. Loading a profile is a privilege boundary — if a profile
/// could relax safety, raise a limit above the global max, or add an enum
/// value the global disallows, loading a profile would escalate the
/// researcher's effective settings. Any loosening attempt fails hard with
/// <c>profile.settings.&lt;kind&gt;.loosenRefused</c>.
/// </para>
/// <para>
/// <b>v0.1 scope.</b> <see cref="Safety"/> is reserved but not yet enforced —
/// a non-empty overrides map is refused with
/// <c>profile.settings.safety.notSupported</c> until a later slice exposes
/// the validator's declared severities, which the tighten check needs.
/// </para>
/// </remarks>
/// <param name="Safety">Per-rule severity overlay (reserved; refused if non-empty in v0.1).</param>
/// <param name="Limits">Numeric-bound overlay (narrows only).</param>
/// <param name="Allowed">Enum-member overlay (subset only).</param>
public sealed record ProfileSettings(
    [property: JsonPropertyName("safety")] ProfileSafetyOverlay? Safety = null,
    [property: JsonPropertyName("limits")] ProfileLimitOverlay? Limits = null,
    [property: JsonPropertyName("allowed")] ProfileAllowedOverlay? Allowed = null);

/// <summary>
/// Reserved per-profile safety overlay. v0.1 refuses a non-empty
/// <see cref="Overrides"/> with <c>profile.settings.safety.notSupported</c>;
/// safety tightening lands once the validator's declared severities are
/// exposed.
/// </summary>
/// <param name="Overrides">Rule-code → severity map.</param>
public sealed record ProfileSafetyOverlay(
    [property: JsonPropertyName("overrides")] IReadOnlyDictionary<string, ValidationSeverity>? Overrides = null);

/// <summary>
/// Per-profile numeric-bound overlay. All fields optional. Each field, if
/// present, must <i>narrow</i> the global bound — raising a max or lowering
/// a min is refused with <c>profile.settings.limits.&lt;field&gt;.loosenRefused</c>.
/// </summary>
public sealed record ProfileLimitOverlay(
    [property: JsonPropertyName("vcpuMin")] int? VcpuMin = null,
    [property: JsonPropertyName("vcpuMax")] int? VcpuMax = null,
    [property: JsonPropertyName("memoryMiBMin")] int? MemoryMiBMin = null,
    [property: JsonPropertyName("memoryMiBMax")] int? MemoryMiBMax = null,
    [property: JsonPropertyName("diskGiBMin")] int? DiskGiBMin = null,
    [property: JsonPropertyName("diskGiBMax")] int? DiskGiBMax = null,
    [property: JsonPropertyName("retentionDaysMin")] int? RetentionDaysMin = null,
    [property: JsonPropertyName("retentionDaysMax")] int? RetentionDaysMax = null,
    [property: JsonPropertyName("extendsChainMaxDepth")] int? ExtendsChainMaxDepth = null,
    [property: JsonPropertyName("maxCheckpointsPerLab")] int? MaxCheckpointsPerLab = null,
    [property: JsonPropertyName("maxAdapterInputBytes")] long? MaxAdapterInputBytes = null);

/// <summary>
/// Per-profile allowed-values overlay. Each enum list, if present, must be a
/// <i>subset</i> of the corresponding global list — adding a new value is
/// refused with <c>profile.settings.allowed.&lt;enum&gt;.loosenRefused</c>.
/// </summary>
/// <param name="Lists">Enum name → allowed values.</param>
public sealed record ProfileAllowedOverlay(
    [property: JsonPropertyName("lists")] IReadOnlyDictionary<string, IReadOnlyList<string>>? Lists = null);
