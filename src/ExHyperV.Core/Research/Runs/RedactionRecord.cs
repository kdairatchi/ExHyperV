using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ExHyperV.Research;

/// <summary>
/// Shape of <c>redaction.json</c>. v0.1 records what each adapter's
/// <see cref="IToolAdapter.SanitizeAsync"/> phase did; T11 populates
/// <see cref="Policies"/> and non-empty <see cref="RedactionAdapterNote.Diff"/>
/// once the policy engine ships. The file shape does not change between
/// T09b and T11 — T11 is purely additive.
/// </summary>
public sealed record RedactionRecord
{
    /// <summary>Only recognised value in v0.1.</summary>
    public const string ExpectedSchemaVersion = "0.1.0";

    /// <summary>Schema version of this record.</summary>
    [JsonPropertyName("schemaVersion")] public required string SchemaVersion { get; init; }

    /// <summary>When the record was written, ISO-8601 UTC.</summary>
    [JsonPropertyName("writtenAtUtc")] public required string WrittenAtUtc { get; init; }

    /// <summary>
    /// False in v0.1 — T11 will flip this to true when the policy engine
    /// runs. A false value with no <see cref="Policies"/> is the honest
    /// "nothing enforced yet" state, distinct from "engine ran with no
    /// matches" (true + empty policies).
    /// </summary>
    [JsonPropertyName("policyEngineActive")] public required bool PolicyEngineActive { get; init; }

    /// <summary>Empty in v0.1.</summary>
    [JsonPropertyName("policies")] public required IReadOnlyList<string> Policies { get; init; }

    /// <summary>Per-adapter record of what the sanitise phase did.</summary>
    [JsonPropertyName("adapterNotes")] public required IReadOnlyList<RedactionAdapterNote> AdapterNotes { get; init; }
}

/// <summary>Per-adapter sanitise summary.</summary>
public sealed record RedactionAdapterNote
{
    /// <summary>Adapter whose sanitise phase this note describes.</summary>
    [JsonPropertyName("adapterId")] public required string AdapterId { get; init; }

    /// <summary>The step that drove the sanitise phase; null when the adapter had none.</summary>
    [JsonPropertyName("sanitizeStepId")] public string? SanitizeStepId { get; init; }

    /// <summary>Count of artifacts the adapter held before sanitise.</summary>
    [JsonPropertyName("artifactsBefore")] public required int ArtifactsBefore { get; init; }

    /// <summary>Count of artifacts the adapter held after sanitise.</summary>
    [JsonPropertyName("artifactsAfter")] public required int ArtifactsAfter { get; init; }

    /// <summary>
    /// Per-artifact diff. Empty in v0.1 (no policy engine). T11 populates
    /// with before/after hashes for each sanitised artifact.
    /// </summary>
    [JsonPropertyName("diff")] public required IReadOnlyList<string> Diff { get; init; }
}
