using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExHyperV.Research;

/// <summary>
/// Source-gen context for settings-overlay file DTOs. Separate from
/// <c>ProfileJsonContext</c> and <c>RunJsonContext</c> because these are
/// loader-input shapes, not persisted manifests.
/// </summary>
[JsonSerializable(typeof(SafetyPolicyFile))]
[JsonSerializable(typeof(LimitPolicyFile))]
[JsonSerializable(typeof(AllowedValuesFile))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, string>))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, IReadOnlyList<string>>))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = false,
    UseStringEnumConverter = true,
    AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    GenerationMode = JsonSourceGenerationMode.Metadata)]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
