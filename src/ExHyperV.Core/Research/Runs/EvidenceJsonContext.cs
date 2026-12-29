using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExHyperV.Research;

/// <summary>
/// Source-generated JSON serializer context for evidence-bundle files.
/// Separate from <c>LabJsonContext</c> / <c>AdapterJsonContext</c>: the
/// bundle schema can evolve without touching lab manifests or adapter
/// outputs.
/// </summary>
[JsonSerializable(typeof(EvidenceManifest))]
[JsonSerializable(typeof(RedactionRecord))]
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
internal sealed partial class EvidenceJsonContext : JsonSerializerContext;
