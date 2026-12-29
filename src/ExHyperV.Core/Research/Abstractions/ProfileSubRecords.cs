using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExHyperV.Research;

/// <summary>Networking isolation posture. Not Hyper-V hardware isolation.</summary>
public sealed record ProfileIsolation
{
    /// <summary>One of <c>offline</c>, <c>private</c>, or <c>networked</c>.</summary>
    [JsonPropertyName("mode")]
    public string Mode { get; init; } = string.Empty;

    /// <summary>When true, running the profile requires attaching a scope record.</summary>
    [JsonPropertyName("scopeRequired")]
    public bool ScopeRequired { get; init; }
}

/// <summary>Researcher-supplied baseline image reference. Hash required.</summary>
public sealed record ProfileBaseImage
{
    /// <summary>Short stable identifier for the baseline (e.g. <c>win11-dev-24h2</c>).</summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    /// <summary>Human-readable version label.</summary>
    [JsonPropertyName("version")]
    public string Version { get; init; } = string.Empty;

    /// <summary>Lowercase 64-char hex SHA-256 of the baseline VHDX bytes.</summary>
    [JsonPropertyName("sha256")]
    public string Sha256 { get; init; } = string.Empty;

    /// <summary>Optional absolute or UNC path to the baseline VHDX on the host.</summary>
    [JsonPropertyName("path")]
    public string? Path { get; init; }
}

/// <summary>Lab sizing in MiB/GiB (matches <c>VmCreationParameters</c>).</summary>
public sealed record ProfileResources
{
    /// <summary>Virtual processor count (1..64).</summary>
    [JsonPropertyName("vcpu")]
    public int Vcpu { get; init; }

    /// <summary>Startup memory in mebibytes (1024² bytes); 512..262144.</summary>
    [JsonPropertyName("memoryMiB")]
    public int MemoryMiB { get; init; }

    /// <summary>Disk size in gibibytes (1024³ bytes); 10..4096.</summary>
    [JsonPropertyName("diskGiB")]
    public int DiskGiB { get; init; }
}

/// <summary>Host↔guest integration flags. All default off for research work.</summary>
public sealed record ProfileIntegration
{
    /// <summary>Whether clipboard redirection is permitted. Must be false in offline mode.</summary>
    [JsonPropertyName("clipboard")]
    public bool Clipboard { get; init; }

    /// <summary>Host folders mapped into the guest. Must be empty in offline mode.</summary>
    [JsonPropertyName("hostMounts")]
    public IReadOnlyList<string> HostMounts { get; init; } = [];

    /// <summary>Whether USB redirection is permitted. Must be false in offline mode.</summary>
    [JsonPropertyName("usb")]
    public bool Usb { get; init; }

    /// <summary>Passthrough device identifiers. Must be empty in offline mode.</summary>
    [JsonPropertyName("passthrough")]
    public IReadOnlyList<string> Passthrough { get; init; } = [];

    /// <summary>Optional Hyper-V Enhanced Session flag. Must be false in offline mode.</summary>
    [JsonPropertyName("enhancedSession")]
    public bool? EnhancedSession { get; init; }
}

/// <summary>A pinned tool adapter the profile relies on.</summary>
public sealed record ProfileTool
{
    /// <summary>Catalogue adapter id (e.g. <c>hash-metadata</c>, <c>procdump-manual</c>).</summary>
    [JsonPropertyName("adapter")]
    public string Adapter { get; init; } = string.Empty;

    /// <summary>Version pin for the adapter.</summary>
    [JsonPropertyName("version")]
    public string Version { get; init; } = string.Empty;

    /// <summary>Where the adapter runs: <c>host</c>, <c>guest</c>, or <c>manual</c>.</summary>
    [JsonPropertyName("side")]
    public string Side { get; init; } = string.Empty;

    /// <summary>Optional binary verification material (hash and/or signature).</summary>
    [JsonPropertyName("verify")]
    public ProfileToolVerification? Verify { get; init; }

    /// <summary>Free-form adapter parameters consumed at run time.</summary>
    [JsonPropertyName("params")]
    public JsonElement? Params { get; init; }
}

/// <summary>Verification material for a pinned tool binary.</summary>
public sealed record ProfileToolVerification
{
    /// <summary>Optional lowercase 64-char hex SHA-256 of the tool binary.</summary>
    [JsonPropertyName("sha256")]
    public string? Sha256 { get; init; }

    /// <summary>Optional Authenticode / GPG signer identity to accept.</summary>
    [JsonPropertyName("signature")]
    public string? Signature { get; init; }
}

/// <summary>A declared step in the profile's execution plan.</summary>
public sealed record ProfileStep
{
    /// <summary>Step identifier, unique within the profile.</summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    /// <summary>Step kind (preflight / provision / run / collect / sanitize / reset / manual).</summary>
    [JsonPropertyName("type")]
    public string Type { get; init; } = string.Empty;

    /// <summary>Optional adapter reference when the step delegates to a tool.</summary>
    [JsonPropertyName("adapter")]
    public string? Adapter { get; init; }

    /// <summary>When true, the step requires an explicit confirmation token.</summary>
    [JsonPropertyName("confirm")]
    public bool? Confirm { get; init; }

    /// <summary>Free-form step parameters passed to the adapter.</summary>
    [JsonPropertyName("params")]
    public JsonElement? Params { get; init; }
}

/// <summary>Evidence-handling rules declared by the profile.</summary>
public sealed record ProfileEvidence
{
    /// <summary>Glob patterns of artefacts to collect into the evidence bundle.</summary>
    [JsonPropertyName("collect")]
    public IReadOnlyList<string>? Collect { get; init; }

    /// <summary>Redaction pattern names applied before bundle finalisation.</summary>
    [JsonPropertyName("redact")]
    public IReadOnlyList<string>? Redact { get; init; }

    /// <summary>Retention policy in days; range 1..3650.</summary>
    [JsonPropertyName("retentionDays")]
    public int? RetentionDays { get; init; }
}
