using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ExHyperV.Research;

/// <summary>
/// JSON payload written by <see cref="HashMetadataAdapter"/> to
/// <c>hash-metadata.json</c> under the run directory.
/// </summary>
/// <remarks>
/// <see cref="InputPath"/> and <see cref="InputSha256"/> describe the file
/// the adapter was asked to hash. In v1 that is the same file as the
/// subject, so <see cref="InputSha256"/> equals <see cref="Sha256"/>. The
/// fields stay distinct so a future adapter that hashes a transformed
/// input (e.g. a PE carved from a memory dump) can populate them
/// differently without a schema change.
/// </remarks>
public sealed record HashMetadataResult
{
    /// <summary>Absolute path of the hashed file.</summary>
    [JsonPropertyName("inputPath")] public required string InputPath { get; init; }

    /// <summary>
    /// SHA-256 of the input bytes. v1: equals <see cref="Sha256"/>.
    /// Reserved for future adapters that hash a transformed input.
    /// </summary>
    [JsonPropertyName("inputSha256")] public required string InputSha256 { get; init; }

    /// <summary>SHA-256 of the file bytes, 64-char lowercase hex.</summary>
    [JsonPropertyName("sha256")] public required string Sha256 { get; init; }

    /// <summary>SHA-1 of the file bytes, 40-char lowercase hex.</summary>
    [JsonPropertyName("sha1")] public required string Sha1 { get; init; }

    /// <summary>MD5 of the file bytes, 32-char lowercase hex.</summary>
    [JsonPropertyName("md5")] public required string Md5 { get; init; }

    /// <summary>File size on disk in bytes.</summary>
    [JsonPropertyName("sizeBytes")] public required long SizeBytes { get; init; }

    /// <summary>Last-write time in UTC, ISO-8601.</summary>
    [JsonPropertyName("mtimeUtc")] public required string MtimeUtc { get; init; }

    /// <summary>File attribute names (e.g. <c>Archive</c>, <c>ReadOnly</c>).</summary>
    [JsonPropertyName("attributes")] public required IReadOnlyList<string> Attributes { get; init; }

    /// <summary>True when the first bytes are the MZ signature.</summary>
    [JsonPropertyName("isPe")] public required bool IsPe { get; init; }

    /// <summary>
    /// PE format descriptor — <c>PE32</c>, <c>PE32+</c>, or null when the
    /// file is not a PE or the header could not be parsed.
    /// </summary>
    [JsonPropertyName("peFormat")] public string? PeFormat { get; init; }

    /// <summary>
    /// Machine name (e.g. <c>I386</c>, <c>Amd64</c>, <c>Arm64</c>). Null
    /// when not PE or header parse failed.
    /// </summary>
    [JsonPropertyName("machine")] public string? Machine { get; init; }

    /// <summary>
    /// Optional-header Subsystem (e.g. <c>WindowsCui</c>, <c>WindowsGui</c>).
    /// Null when not PE or header parse failed.
    /// </summary>
    [JsonPropertyName("subsystem")] public string? Subsystem { get; init; }

    /// <summary>
    /// RVA of the entry point. Null when not PE or header parse failed.
    /// </summary>
    [JsonPropertyName("entryPoint")] public int? EntryPoint { get; init; }

    /// <summary>
    /// COFF header TimeDateStamp — seconds since 1970. Null when not PE or
    /// header parse failed.
    /// </summary>
    [JsonPropertyName("timeDateStamp")] public int? TimeDateStamp { get; init; }

    /// <summary>
    /// Non-null when <see cref="IsPe"/> is true but the PE header could not
    /// be read (truncated header, unsupported magic, etc.). The hash still
    /// succeeded; the sample is just malformed. Bug-bounty samples often
    /// are, so this is a warning in the artifact, not a failure of the
    /// adapter run.
    /// </summary>
    [JsonPropertyName("peParseError")] public string? PeParseError { get; init; }
}
