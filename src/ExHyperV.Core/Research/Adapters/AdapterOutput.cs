using System;
using System.Collections.Generic;

namespace ExHyperV.Research;

/// <summary>
/// Output of an <see cref="IToolAdapter"/> phase. Immutable. The bundle
/// writer in T09 folds multiple adapter outputs into one <c>manifest.json</c>.
/// </summary>
/// <param name="Artifacts">
/// File references relative to the run directory. Empty if the phase
/// produced nothing (e.g. a no-op sanitise).
/// </param>
/// <param name="Metadata">
/// Adapter-level key/value metadata (e.g.
/// <c>target.pefile.format=PE32+</c>). Not per-artifact — per-artifact
/// facts belong in <see cref="CollectedArtifact"/>.
/// </param>
public sealed record AdapterOutput(
    IReadOnlyList<CollectedArtifact> Artifacts,
    IReadOnlyDictionary<string, string> Metadata)
{
    /// <summary>An empty output with no artifacts and no metadata.</summary>
    public static AdapterOutput Empty { get; } = new([], new Dictionary<string, string>());
}

/// <summary>
/// One file produced by an adapter. The adapter writes the file under the
/// run directory; the runner hashes it afterwards for cross-verification
/// against <see cref="Sha256"/>.
/// </summary>
/// <param name="RelativePath">
/// Path relative to the run directory. Forward slashes; no leading slash;
/// no <c>..</c> segments.
/// </param>
/// <param name="Sha256">SHA-256 of the written bytes, 64-char lowercase hex.</param>
/// <param name="SizeBytes">Bytes on disk.</param>
/// <param name="CollectedAtUtc">When the artifact was written.</param>
/// <param name="ContentType">
/// IANA media type when known (e.g. <c>application/json</c>), null for
/// opaque binary.
/// </param>
public sealed record CollectedArtifact(
    string RelativePath,
    string Sha256,
    long SizeBytes,
    DateTimeOffset CollectedAtUtc,
    string? ContentType);
