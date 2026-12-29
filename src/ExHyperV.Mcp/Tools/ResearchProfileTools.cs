using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Mcp.Hosting;
using ExHyperV.Research;
using ExHyperV.Tools;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace ExHyperV.Mcp.Tools;

/// <summary>
/// MCP surface for the research workbench's profile layer — read-only
/// list / get / resolve over built-in profiles. User overlays and canonical
/// SHA-256 come from <see cref="ProfileResolver"/>.
/// </summary>
/// <remarks>
/// Resolve surfaces validator findings as its error payload: a shipped
/// profile whose <c>baseImage</c> is the <c>REPLACE_ME</c> sentinel fails
/// resolve with <c>profile.baseImage.sha256.pattern</c>, giving the
/// researcher the dotted code they need to overlay.
/// </remarks>
[McpServerToolType]
public sealed class ResearchProfileTools(IResearchProfileStore store, ProfileResolver resolver)
{
    [CoreBinding(typeof(IResearchProfileStore), nameof(IResearchProfileStore.ListIds))]
    [McpServerTool(Name = "research_profile_list", Title = "List Research Profiles", ReadOnly = true, OpenWorld = false)]
    [Description("List the IDs of every built-in research profile embedded in the current Core assembly.")]
    public Task<CallToolResult> List(CancellationToken cancellationToken = default) => ToolReply.Run(() =>
    {
        IReadOnlyList<string> ids = store.ListIds();
        return Task.FromResult(ToolReply.From(ApiResponse<IReadOnlyList<string>>.Ok(ids)));
    });

    [CoreBinding(typeof(IResearchProfileStore), nameof(IResearchProfileStore.GetAsync), typeof(string), typeof(CancellationToken))]
    [McpServerTool(Name = "research_profile_get", Title = "Get Research Profile", ReadOnly = true, OpenWorld = false)]
    [Description("Load and validate a built-in research profile by ID without composing its extends chain.")]
    public Task<CallToolResult> Get(
        [Description("Built-in profile id, e.g. 'windows-binary-triage'.")] string id,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await store.GetAsync(id, cancellationToken)));

    [CoreBinding(typeof(ProfileResolver), nameof(ProfileResolver.ResolveAsync), typeof(string), typeof(CancellationToken))]
    [McpServerTool(Name = "research_profile_resolve", Title = "Resolve Research Profile", ReadOnly = true, OpenWorld = false)]
    [Description("Compose the profile against its extends chain, compute a canonical SHA-256, and re-validate. Fails with the first Error-severity finding (e.g. baseImage sentinel) when the resolved profile is not yet usable.")]
    public Task<CallToolResult> Resolve(
        [Description("Profile id to resolve.")] string id,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await resolver.ResolveAsync(id, cancellationToken)));
}
