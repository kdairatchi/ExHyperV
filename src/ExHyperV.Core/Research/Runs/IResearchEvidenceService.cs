using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// External seam for evidence commit and verification, by run id. MCP
/// tools and future UI consume this interface; they never pass bundle
/// paths or completion records directly.
/// </summary>
/// <remarks>
/// <para>
/// The service resolves the bundle path from configured settings and the
/// run id internally. It reads the authoritative [[Completion]] from the
/// persisted store and the authoritative run state from the run service.
/// </para>
/// <para>
/// Verification is checksum-based — see <c>GLOSSARY.md</c> and
/// <c>docs/adr/0001-evidence-integrity-only-no-provenance.md</c>. Results
/// report authenticated provenance as "not evaluated" distinctly from
/// integrity.
/// </para>
/// </remarks>
public interface IResearchEvidenceService
{
    /// <summary>
    /// Commit the evidence bundle for <paramref name="runId"/>. Refuses
    /// while the run is still Running (prevents commit over live
    /// execution), refuses if a manifest is already committed (prevents
    /// silent re-finalization), and refuses if no persisted completion is
    /// available.
    /// </summary>
    Task<ApiResponse<FinalizationReceipt>> FinalizeAsync(string runId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Verify the committed evidence bundle for <paramref name="runId"/>.
    /// Reports integrity (checksum) as <c>ChecksumVerified</c> and
    /// authenticated provenance as <c>ProvenanceVerified</c> (null in
    /// v0.1). File diffs are reported as distinct Missing / Modified
    /// (in <c>Files</c>), Extra (in <c>ExtraFiles</c>), Incomplete (in
    /// <c>IncompleteFiles</c>).
    /// </summary>
    Task<ApiResponse<BundleVerificationResult>> VerifyAsync(string runId, CancellationToken cancellationToken = default);
}
