using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExHyperV.Research;

/// <summary>A declared research workbench profile. Immutable.</summary>
/// <remarks>
/// Deserialised from JSON via <see cref="ProfileJsonContext"/>.
/// Field defaults are intentionally empty so missing required fields surface
/// as validation failures with structured codes rather than deserialisation
/// exceptions.
/// </remarks>
public sealed record Profile
{
    /// <summary>Schema contract version this profile is written against; current is <c>0.1.0</c>.</summary>
    [JsonPropertyName("schemaVersion")]
    public string SchemaVersion { get; init; } = string.Empty;

    /// <summary>Stable lowercase-slug identifier matching <c>^[a-z0-9][a-z0-9-]{2,63}$</c>.</summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    /// <summary>Monotonic revision; must be bumped on any semantic change to the profile.</summary>
    [JsonPropertyName("revision")]
    public int Revision { get; init; }

    /// <summary>Optional parent profile id; resolution is handled by <c>ProfileResolver</c> in T2.</summary>
    [JsonPropertyName("extends")]
    public string? Extends { get; init; }

    /// <summary>Human-readable display name.</summary>
    [JsonPropertyName("name")]
    public string Name { get; init; } = string.Empty;

    /// <summary>Free-form description shown to the researcher; may include overlay instructions.</summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>Guest OS family: <c>windows</c>, <c>linux</c>, or <c>any</c>.</summary>
    [JsonPropertyName("osFamily")]
    public string OsFamily { get; init; } = string.Empty;

    /// <summary>Networking isolation posture (offline / private / networked).</summary>
    [JsonPropertyName("isolation")]
    public ProfileIsolation Isolation { get; init; } = new();

    /// <summary>Researcher-supplied baseline image reference (id, version, SHA-256 hash).</summary>
    [JsonPropertyName("baseImage")]
    public ProfileBaseImage BaseImage { get; init; } = new();

    /// <summary>Lab resource sizing (vCPU, memory in MiB, disk in GiB).</summary>
    [JsonPropertyName("resources")]
    public ProfileResources Resources { get; init; } = new();

    /// <summary>Host↔guest integration flags; all default off.</summary>
    [JsonPropertyName("integration")]
    public ProfileIntegration Integration { get; init; } = new();

    /// <summary>Confirmation tokens the researcher must present for gated operations.</summary>
    [JsonPropertyName("confirmations")]
    public IReadOnlyList<string>? Confirmations { get; init; }

    /// <summary>Pinned adapter catalogue the profile relies on.</summary>
    [JsonPropertyName("tools")]
    public IReadOnlyList<ProfileTool>? Tools { get; init; }

    /// <summary>Ordered steps the profile prescribes; must contain at least one entry.</summary>
    [JsonPropertyName("steps")]
    public IReadOnlyList<ProfileStep> Steps { get; init; } = [];

    /// <summary>Evidence-handling rules (collect patterns, redaction patterns, retention).</summary>
    [JsonPropertyName("evidence")]
    public ProfileEvidence? Evidence { get; init; }

    /// <summary>Free-form parameter bag; adapters read keys via the resolver.</summary>
    [JsonPropertyName("params")]
    public JsonElement? Params { get; init; }

    /// <summary>
    /// Optional tightening overlay on the loaded global <see cref="ResearchSettings"/>.
    /// Present only in schema-v0.1.1 profiles; see <see cref="ProfileSettings"/>
    /// for the tighten-only invariant.
    /// </summary>
    [JsonPropertyName("settings")]
    public ProfileSettings? Settings { get; init; }
}
