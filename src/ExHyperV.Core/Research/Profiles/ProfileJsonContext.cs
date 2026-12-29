using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExHyperV.Research;

/// <summary>Source-generated JSON metadata for profile deserialisation.</summary>
/// <remarks>
/// Trim-safe: Core publishes with <c>PublishTrimmed=true; TrimMode=full</c>
/// under <c>SelfContained</c>. All profile JSON goes through this context.
/// </remarks>
[JsonSerializable(typeof(Profile))]
[JsonSerializable(typeof(ProfileIsolation))]
[JsonSerializable(typeof(ProfileBaseImage))]
[JsonSerializable(typeof(ProfileResources))]
[JsonSerializable(typeof(ProfileIntegration))]
[JsonSerializable(typeof(ProfileTool))]
[JsonSerializable(typeof(ProfileToolVerification))]
[JsonSerializable(typeof(ProfileStep))]
[JsonSerializable(typeof(ProfileEvidence))]
[JsonSerializable(typeof(ProfileSettings))]
[JsonSerializable(typeof(ProfileSafetyOverlay))]
[JsonSerializable(typeof(ProfileLimitOverlay))]
[JsonSerializable(typeof(ProfileAllowedOverlay))]
[JsonSerializable(typeof(ValidationSeverity))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, ValidationSeverity>))]
[JsonSerializable(typeof(IReadOnlyDictionary<string, IReadOnlyList<string>>))]
[JsonSerializable(typeof(IReadOnlyList<string>))]
[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = false,
    AllowTrailingCommas = false,
    UseStringEnumConverter = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    GenerationMode = JsonSourceGenerationMode.Metadata)]
internal sealed partial class ProfileJsonContext : JsonSerializerContext;
