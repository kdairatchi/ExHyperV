using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExHyperV.Research;

/// <summary>
/// Source-generated JSON context for persisted <see cref="ResearchRunCompletion"/>
/// records. Kept separate from <c>RunJsonContext</c> so the completion
/// schema can evolve independently.
/// </summary>
[JsonSerializable(typeof(ResearchRunCompletion))]
[JsonSerializable(typeof(AdapterRunRecord))]
[JsonSerializable(typeof(AdapterPhaseRecord))]
[JsonSerializable(typeof(AdapterOutput))]
[JsonSerializable(typeof(CollectedArtifact))]
[JsonSerializable(typeof(ToolMetadata))]
[JsonSerializable(typeof(ToolVerification))]
[JsonSerializable(typeof(IReadOnlyList<AdapterRunRecord>))]
[JsonSerializable(typeof(IReadOnlyList<AdapterPhaseRecord>))]
[JsonSerializable(typeof(IReadOnlyList<CollectedArtifact>))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, string>))]
[JsonSerializable(typeof(RunState))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = false,
    UseStringEnumConverter = true,
    WriteIndented = true,
    AllowTrailingCommas = false,
    ReadCommentHandling = JsonCommentHandling.Skip,
    GenerationMode = JsonSourceGenerationMode.Metadata,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
internal sealed partial class CompletionJsonContext : JsonSerializerContext;
