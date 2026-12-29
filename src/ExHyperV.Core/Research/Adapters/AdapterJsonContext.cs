using System.Text.Json.Serialization;

namespace ExHyperV.Research;

/// <summary>
/// Source-generated JSON serializer context for adapter outputs. Kept
/// separate from <c>LabJsonContext</c> so adapter DTOs can evolve
/// without rebuilding lab manifests.
/// </summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    GenerationMode = JsonSourceGenerationMode.Default,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(HashMetadataResult))]
internal sealed partial class AdapterJsonContext : JsonSerializerContext
{
}
