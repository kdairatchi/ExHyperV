using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// Finalises an evidence bundle: writes <c>evidence-manifest.json</c>,
/// <c>redaction.json</c>, and <c>manifest.sha256</c> under the bundle
/// root. The writer owns commit-point semantics — <c>manifest.sha256</c>
/// is written last, and only after every other file is in place with its
/// final name.
/// </summary>
/// <remarks>
/// <para>
/// A bundle is "committed" when <c>manifest.sha256</c> exists at its final
/// name. A verifier sees a bundle without <c>manifest.sha256</c> as
/// incomplete (crash before commit); a bundle with <c>*.writing</c> files
/// as incomplete (crash mid-write).
/// </para>
/// <para>
/// The writer refuses to finalise over an existing committed bundle —
/// immutability is the bundle's contract. Re-running produces a new
/// <c>runId</c> and a new bundle directory.
/// </para>
/// </remarks>
public interface IResearchEvidenceBundleWriter
{
    /// <summary>
    /// Finalise the bundle under <paramref name="bundleRoot"/>, folding in
    /// the runner's completion record. Any files already under
    /// <c>bundleRoot/artifacts/</c> at call time (written by T09a) are
    /// included in <c>manifest.sha256</c>.
    /// </summary>
    Task<ApiResponse> FinalizeAsync(
        string bundleRoot,
        ResearchRunCompletion completion,
        CancellationToken cancellationToken);
}
