using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExHyperV.Research;

/// <summary>Source-gen context for <see cref="Lab"/> manifests.</summary>
[JsonSerializable(typeof(Lab))]
[JsonSerializable(typeof(LabState))]
[JsonSerializable(typeof(LabCheckpoint))]
[JsonSerializable(typeof(LabCheckpointKind))]
[JsonSerializable(typeof(System.Guid?))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = false,
    UseStringEnumConverter = true,
    WriteIndented = true,
    AllowTrailingCommas = false,
    ReadCommentHandling = JsonCommentHandling.Skip,
    GenerationMode = JsonSourceGenerationMode.Metadata,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
internal sealed partial class LabJsonContext : JsonSerializerContext;
