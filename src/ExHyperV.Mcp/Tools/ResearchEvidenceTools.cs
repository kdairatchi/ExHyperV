using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Mcp.Hosting;
using ExHyperV.Research;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace ExHyperV.Mcp.Tools;

/// <summary>
/// MCP surface for the research workbench's evidence lifecycle — commit
/// and verify, by run id only.
/// </summary>
/// <remarks>
/// <para>
/// Callers pass a run id. The server resolves the bundle path from
/// configured settings, reads the authoritative completion from the
/// persisted store, and reads the authoritative run state from the run
/// service. Caller-supplied bundle paths, completion records, or file
/// hashes are not accepted — see <c>GLOSSARY.md</c> and
/// <c>docs/adr/0001-evidence-integrity-only-no-provenance.md</c>.
/// </para>
/// <para>
/// Finalize refuses while the run is still Running, refuses when a
/// manifest is already committed, and refuses when no persisted
/// completion is available. Verify reports integrity as
/// <c>ChecksumVerified</c> and authenticated provenance as
/// <c>ProvenanceVerified</c> (null in v0.1).
/// </para>
/// </remarks>
[McpServerToolType]
public sealed class ResearchEvidenceTools(IResearchEvidenceService evidence)
{
    [CoreBinding(typeof(IResearchEvidenceService), nameof(IResearchEvidenceService.FinalizeAsync), typeof(string), typeof(CancellationToken))]
    [McpServerTool(Name = "research_evidence_finalize", Title = "Finalize Research Evidence Bundle", Destructive = true, OpenWorld = false)]
    [Description("Commit the evidence bundle for a terminal run. Resolves the bundle path from configured settings and reads the authoritative completion from persistent storage. Refuses while the run is still Running, refuses re-finalization of a committed bundle, refuses when no completion is persisted. Returns a receipt that includes the final state and a hash of the committed manifest.")]
    public Task<CallToolResult> Finalize(
        [Description("Run id.")] string runId,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await evidence.FinalizeAsync(runId, cancellationToken)));

    [CoreBinding(typeof(IResearchEvidenceService), nameof(IResearchEvidenceService.VerifyAsync), typeof(string), typeof(CancellationToken))]
    [McpServerTool(Name = "research_evidence_verify", Title = "Verify Research Evidence Bundle", ReadOnly = true, OpenWorld = false)]
    [Description("Verify the committed evidence bundle for a run. Reports missing and modified files in the Files list, extra files in ExtraFiles, interrupted writes in IncompleteFiles, integrity (checksum) in ChecksumVerified, authenticated provenance in ProvenanceVerified (null in v0.1 — signing not yet implemented).")]
    public Task<CallToolResult> Verify(
        [Description("Run id.")] string runId,
        CancellationToken cancellationToken = default) => ToolReply.Run(async () =>
        ToolReply.From(await evidence.VerifyAsync(runId, cancellationToken)));
}
