using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ExHyperV.Research;

/// <summary>
/// Shape of <c>evidence-manifest.json</c>, written by
/// <see cref="IResearchEvidenceBundleWriter.FinalizeAsync"/>. Separate from
/// T05's <c>run.json</c>: <c>run.json</c> is the run's lifecycle state
/// (mutable during the run); this manifest is the bundle's immutable
/// inventory of adapters executed and artifacts produced.
/// </summary>
/// <remarks>
/// Schema version is pinned at <c>0.1.0</c>. A later bump must preserve
/// the ability to parse older bundles — the verifier should never fail on
/// an older-but-recognised shape.
/// </remarks>
public sealed record EvidenceManifest
{
    /// <summary>Only recognised value in v0.1.</summary>
    public const string ExpectedSchemaVersion = "0.1.0";

    /// <summary>Schema version of this manifest.</summary>
    [JsonPropertyName("schemaVersion")] public required string SchemaVersion { get; init; }

    /// <summary>Run identifier whose evidence this manifest describes.</summary>
    [JsonPropertyName("runId")] public required string RunId { get; init; }

    /// <summary>When the manifest was committed, ISO-8601 UTC.</summary>
    [JsonPropertyName("writtenAtUtc")] public required string WrittenAtUtc { get; init; }

    /// <summary>Final state of the run at the moment the manifest was written.</summary>
    [JsonPropertyName("finalState")] public required RunState FinalState { get; init; }

    /// <summary>One entry per adapter that participated in the run.</summary>
    [JsonPropertyName("adapters")] public required IReadOnlyList<EvidenceAdapterRecord> Adapters { get; init; }
}

/// <summary>Per-adapter entry under <see cref="EvidenceManifest.Adapters"/>.</summary>
public sealed record EvidenceAdapterRecord
{
    /// <summary>Stable adapter id (matches <see cref="ToolMetadata.Id"/>).</summary>
    [JsonPropertyName("adapterId")] public required string AdapterId { get; init; }

    /// <summary>Human-readable adapter name as declared by the adapter's metadata.</summary>
    [JsonPropertyName("displayName")] public required string DisplayName { get; init; }

    /// <summary>Pinned version string captured at run time.</summary>
    [JsonPropertyName("version")] public required string Version { get; init; }

    /// <summary>Where the adapter ran: <c>host</c>, <c>guest</c>, or <c>manual</c>.</summary>
    [JsonPropertyName("side")] public required string Side { get; init; }

    /// <summary>Per-phase outcomes for this adapter.</summary>
    [JsonPropertyName("phases")] public required IReadOnlyList<EvidencePhaseRecord> Phases { get; init; }

    /// <summary>Artifacts produced by this adapter, as found on disk at manifest time.</summary>
    [JsonPropertyName("artifacts")] public required IReadOnlyList<EvidenceArtifactRecord> Artifacts { get; init; }
}

/// <summary>Per-phase entry under <see cref="EvidenceAdapterRecord.Phases"/>.</summary>
public sealed record EvidencePhaseRecord
{
    /// <summary>Phase name — <c>preflight</c>, <c>run</c>, <c>collect</c>, <c>sanitize</c>, or <c>cleanup</c>.</summary>
    [JsonPropertyName("phase")] public required string Phase { get; init; }

    /// <summary>The <see cref="ProfileStep.Id"/> that drove this invocation; null for the implicit cleanup pass.</summary>
    [JsonPropertyName("stepId")] public string? StepId { get; init; }

    /// <summary>True when the adapter returned success for this phase.</summary>
    [JsonPropertyName("succeeded")] public required bool Succeeded { get; init; }

    /// <summary>Dotted error code when the phase failed; null otherwise.</summary>
    [JsonPropertyName("errorCode")] public string? ErrorCode { get; init; }

    /// <summary>Human-readable error when the phase failed; null otherwise.</summary>
    [JsonPropertyName("errorMessage")] public string? ErrorMessage { get; init; }
}

/// <summary>Per-artifact entry under <see cref="EvidenceAdapterRecord.Artifacts"/>.</summary>
/// <remarks>
/// <see cref="RelativePath"/> is always relative to the bundle root, with
/// forward slashes, and always begins with <c>artifacts/&lt;adapterId&gt;/</c>.
/// </remarks>
public sealed record EvidenceArtifactRecord
{
    /// <summary>Path relative to the bundle root; forward slashes; no leading slash.</summary>
    [JsonPropertyName("relativePath")] public required string RelativePath { get; init; }

    /// <summary>SHA-256 of the bytes on disk at commit time, 64-char lowercase hex.</summary>
    [JsonPropertyName("sha256")] public required string Sha256 { get; init; }

    /// <summary>Bytes on disk at commit time.</summary>
    [JsonPropertyName("sizeBytes")] public required long SizeBytes { get; init; }

    /// <summary>When the artifact was collected, ISO-8601 UTC.</summary>
    [JsonPropertyName("collectedAtUtc")] public required string CollectedAtUtc { get; init; }

    /// <summary>IANA media type when the adapter supplied one; null for opaque binary.</summary>
    [JsonPropertyName("contentType")] public string? ContentType { get; init; }

    /// <summary>Phase that produced this artifact — <c>run</c>, <c>collect</c>, or <c>sanitize</c>.</summary>
    [JsonPropertyName("fromPhase")] public required string FromPhase { get; init; }
}
