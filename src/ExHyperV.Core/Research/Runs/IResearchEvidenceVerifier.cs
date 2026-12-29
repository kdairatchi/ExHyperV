using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// Verifies a committed evidence bundle: every file listed in
/// <c>manifest.sha256</c> is present and matches its recorded hash, no
/// unlisted files hide inside the bundle, no <c>*.writing</c> files
/// remain from a crashed write.
/// </summary>
/// <remarks>
/// <para>
/// A researcher adding a <c>notes.md</c> after bundle commit is legitimate
/// post-write annotation and surfaces as a <see cref="ValidationSeverity.Warning"/>
/// — the bundle still verifies. Tampering with a listed file (bytes changed,
/// file removed) is an <see cref="ValidationSeverity.Error"/> — the bundle
/// does not verify.
/// </para>
/// <para>
/// A bundle with no <c>manifest.sha256</c> is <b>incomplete</b>, not
/// tampered: it looks exactly like a crash before commit. The verifier
/// surfaces it as such.
/// </para>
/// </remarks>
public interface IResearchEvidenceVerifier
{
    /// <summary>
    /// Verify the committed bundle under <paramref name="bundlePath"/>.
    /// Returns a <see cref="BundleVerificationResult"/> describing per-file
    /// and bundle-wide status.
    /// </summary>
    Task<ApiResponse<BundleVerificationResult>> VerifyAsync(
        string bundlePath,
        CancellationToken cancellationToken);
}
