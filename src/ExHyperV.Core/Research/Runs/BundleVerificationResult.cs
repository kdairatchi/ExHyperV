using System.Collections.Generic;

namespace ExHyperV.Research;

/// <summary>
/// Result of <see cref="IResearchEvidenceVerifier.VerifyAsync"/>.
/// <see cref="Verified"/> is true iff no entry in <see cref="Problems"/>
/// has <see cref="ValidationSeverity.Error"/> severity.
/// </summary>
public sealed record BundleVerificationResult(
    bool Verified,
    IReadOnlyList<BundleFileCheck> Files,
    IReadOnlyList<BundleProblem> Problems)
{
    /// <summary>
    /// Files present in the bundle but not listed in <c>manifest.sha256</c>,
    /// excluding the manifest itself and any <c>*.writing</c> sidecars.
    /// Legitimate post-commit annotation, or stale leftover; never an
    /// integrity violation on its own.
    /// </summary>
    public IReadOnlyList<string> ExtraFiles { get; init; } = [];

    /// <summary>
    /// Files still carrying the <c>.writing</c> sidecar suffix. Indicates
    /// the bundle was interrupted before commit — distinct from tampering.
    /// </summary>
    public IReadOnlyList<string> IncompleteFiles { get; init; } = [];

    /// <summary>
    /// True iff every listed file's bytes still hash to the manifest value
    /// and no incomplete sidecars remain. Aliases <see cref="Verified"/>,
    /// which is retained for backward compatibility. See
    /// <c>GLOSSARY.md</c> — Evidence integrity.
    /// </summary>
    public bool ChecksumVerified => Verified;

    /// <summary>
    /// Authenticated-provenance outcome. Null in v0.1 — not evaluated;
    /// signing is not implemented. See
    /// <c>docs/adr/0001-evidence-integrity-only-no-provenance.md</c>.
    /// </summary>
    public bool? ProvenanceVerified { get; init; }
}

/// <summary>One file listed in <c>manifest.sha256</c>, with its verify status.</summary>
/// <param name="RelativePath">Path as listed in the manifest.</param>
/// <param name="ExpectedSha256">Hash as listed in the manifest.</param>
/// <param name="ActualSha256">
/// Hash computed from bytes on disk. Null when <see cref="Status"/> is
/// <see cref="BundleFileStatus.Missing"/>.
/// </param>
/// <param name="Status">Match / mismatch / missing.</param>
public sealed record BundleFileCheck(
    string RelativePath,
    string ExpectedSha256,
    string? ActualSha256,
    BundleFileStatus Status);

/// <summary>Per-file verify outcome.</summary>
public enum BundleFileStatus
{
    /// <summary>The on-disk bytes hash to the manifest value.</summary>
    Match,
    /// <summary>The file exists but its bytes don't match the manifest.</summary>
    Mismatch,
    /// <summary>The manifest lists a file that is not on disk.</summary>
    Missing,
}

/// <summary>A verifier-level finding, scoped to the bundle as a whole.</summary>
/// <param name="Code">Stable code, e.g. <c>bundle.missingManifest</c>.</param>
/// <param name="Message">One-line human-readable description.</param>
/// <param name="Severity">
/// <see cref="ValidationSeverity.Error"/> flips <see cref="BundleVerificationResult.Verified"/>
/// to false; <see cref="ValidationSeverity.Warning"/> does not.
/// </param>
public sealed record BundleProblem(
    string Code,
    string Message,
    ValidationSeverity Severity);
