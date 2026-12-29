using System.ComponentModel;
using ExHyperV.Mcp.Hosting;
using ExHyperV.Research;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace ExHyperV.Mcp.Tools;

/// <summary>
/// MCP surface for the research workbench's settings overlays — the
/// researcher-facing read/write/reset over the safety-policy, limit-policy
/// and allowed-values files.
/// </summary>
/// <remarks>
/// Every write runs through the same loader validation the next read would
/// run, with the pending file validated before it replaces the live overlay.
/// A write that would fail to load is refused at write time.
/// </remarks>
[McpServerToolType]
public sealed class ResearchSettingsTools(IResearchSettingsService service)
{
    [CoreBinding(typeof(IResearchSettingsService), nameof(IResearchSettingsService.LoadAsync), typeof(CancellationToken))]
    [McpServerTool(Name = "research_settings_get", Title = "Get Research Settings", ReadOnly = true, OpenWorld = false)]
    [Description("Return the effective research settings — defaults plus every overlay that loaded — along with per-file provenance and any non-fatal issues.")]
    public Task<CallToolResult> Get(CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await service.LoadAsync(cancellationToken)));

    [CoreBinding(typeof(IResearchSettingsService), nameof(IResearchSettingsService.SetSafetyOverrideAsync),
        typeof(string), typeof(ValidationSeverity), typeof(CancellationToken))]
    [McpServerTool(Name = "research_settings_set_safety_override", Title = "Set Safety Override", Destructive = false, OpenWorld = false)]
    [Description("Add or replace a safety-policy override for a rule code. Invariant codes are refused.")]
    public Task<CallToolResult> SetSafetyOverride(
        [Description("Validator rule code, e.g. 'profile.resources.memory.tight'.")] string code,
        [Description("Target severity: Error, Warning, Preference, or Skipped.")] ValidationSeverity severity,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await service.SetSafetyOverrideAsync(code, severity, cancellationToken)));

    [CoreBinding(typeof(IResearchSettingsService), nameof(IResearchSettingsService.RemoveSafetyOverrideAsync),
        typeof(string), typeof(CancellationToken))]
    [McpServerTool(Name = "research_settings_remove_safety_override", Title = "Remove Safety Override", Destructive = false, OpenWorld = false)]
    [Description("Remove a safety-policy override for a rule code. Idempotent — absent codes succeed without writing.")]
    public Task<CallToolResult> RemoveSafetyOverride(
        [Description("Validator rule code whose override to remove.")] string code,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await service.RemoveSafetyOverrideAsync(code, cancellationToken)));

    [CoreBinding(typeof(IResearchSettingsService), nameof(IResearchSettingsService.SetAllowedValuesAsync),
        typeof(string), typeof(IReadOnlyList<string>), typeof(CancellationToken))]
    [McpServerTool(Name = "research_settings_set_allowed_values", Title = "Set Allowed Values", Destructive = false, OpenWorld = false)]
    [Description("Replace the allowed-values list for one profile enum (e.g. 'osFamily'). Removing a value a shipped profile depends on is refused.")]
    public Task<CallToolResult> SetAllowedValues(
        [Description("Enum name: osFamily, isolationMode, confirmations, stepType, or toolSide.")] string enumName,
        [Description("Replacement list of allowed values for the enum.")] IReadOnlyList<string> values,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await service.SetAllowedValuesAsync(enumName, values, cancellationToken)));

    [CoreBinding(typeof(IResearchSettingsService), nameof(IResearchSettingsService.ResetAsync), typeof(CancellationToken))]
    [McpServerTool(Name = "research_settings_reset", Title = "Reset Research Settings", Destructive = true, OpenWorld = false)]
    [Description("Delete every overlay file (safety/limits/allowed). Returns which files were deleted and which were already absent.")]
    public Task<CallToolResult> Reset(CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await service.ResetAsync(cancellationToken)));
}
