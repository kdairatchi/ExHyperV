using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExHyperV.Research;

/// <summary>
/// System.Text.Json source-generation context for <see cref="Run"/> and its
/// value records. Required for trim-safe (de)serialisation under
/// <c>PublishTrimmed=true</c>.
/// </summary>
[JsonSerializable(typeof(Run))]
[JsonSerializable(typeof(RunConfirmation))]
[JsonSerializable(typeof(RunStepOutcome))]
[JsonSerializable(typeof(RunState))]
[JsonSerializable(typeof(RunStepState))]
[JsonSerializable(typeof(ProfileValidationFinding))]
[JsonSerializable(typeof(ValidationSeverity))]
[JsonSerializable(typeof(System.Collections.Generic.IReadOnlyList<string>))]
[JsonSerializable(typeof(System.Collections.Generic.IReadOnlyList<RunConfirmation>))]
[JsonSerializable(typeof(System.Collections.Generic.IReadOnlyList<RunStepOutcome>))]
[JsonSerializable(typeof(System.Collections.Generic.IReadOnlyList<ProfileValidationFinding>))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    PropertyNameCaseInsensitive = false,
    UseStringEnumConverter = true,
    WriteIndented = true,
    AllowTrailingCommas = false,
    ReadCommentHandling = JsonCommentHandling.Skip,
    GenerationMode = JsonSourceGenerationMode.Metadata,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
internal sealed partial class RunJsonContext : JsonSerializerContext;
