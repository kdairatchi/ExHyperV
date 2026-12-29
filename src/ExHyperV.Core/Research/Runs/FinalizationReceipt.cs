using System;

namespace ExHyperV.Research;

/// <summary>
/// Return shape of <see cref="IResearchEvidenceService.FinalizeAsync"/>:
/// compact proof of commit without leaking the bundle's filesystem layout
/// to callers. See <c>GLOSSARY.md</c> for Completion and Evidence integrity.
/// </summary>
/// <param name="RunId">Run whose bundle was committed.</param>
/// <param name="FinalState">Final run state captured at commit.</param>
/// <param name="ManifestSha256">
/// Hex SHA-256 of the committed <c>manifest.sha256</c> file — the commit
/// witness. A later verify returns the same hash as long as the manifest
/// has not been rewritten.
/// </param>
/// <param name="ArtifactCount">Count of artifacts listed in the committed manifest.</param>
/// <param name="WrittenAtUtc">ISO-8601 UTC time the manifest was committed.</param>
public sealed record FinalizationReceipt(
    string RunId,
    RunState FinalState,
    string ManifestSha256,
    int ArtifactCount,
    DateTime WrittenAtUtc);
