namespace ExHyperV.Research;

/// <summary>
/// On-disk shape of <c>limit-policy.json</c>. Every bound is nullable so a
/// researcher can override a single field without re-stating the rest.
/// Unspecified fields fall back to <see cref="LimitPolicy.Default"/>.
/// </summary>
/// <remarks>
/// Hard-fail rules in <see cref="ResearchSettingsLoader"/>:
/// <list type="bullet">
/// <item>any bound &lt; 1 → <c>settings.limits.&lt;field&gt;.nonPositive</c>;</item>
/// <item>any max &lt; min after merge → <c>settings.limits.&lt;field&gt;.maxBelowMin</c>;</item>
/// <item>schemaVersion mismatch → <c>settings.limits.schemaVersion.unsupported</c>;</item>
/// <item>unparseable file → <c>settings.limits.parse.failed</c>.</item>
/// </list>
/// </remarks>
internal sealed record LimitPolicyFile(
    string? SchemaVersion,
    int? VcpuMin,
    int? VcpuMax,
    int? MemoryMiBMin,
    int? MemoryMiBMax,
    int? DiskGiBMin,
    int? DiskGiBMax,
    int? RetentionDaysMin,
    int? RetentionDaysMax,
    int? ExtendsChainMaxDepth,
    int? MaxCheckpointsPerLab,
    long? MaxAdapterInputBytes)
{
    /// <summary>The only schema version v0.1 recognises for <c>limit-policy.json</c>.</summary>
    public const string ExpectedSchemaVersion = "0.1.0";
}
