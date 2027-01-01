using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// Host-side adapter that computes SHA-256/SHA-1/MD5 of a file, reads its
/// basic metadata, and if the file is a PE, parses its COFF/Optional
/// headers. Emits one JSON artifact, <c>hash-metadata.json</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Single-pass hashing.</b> Three <see cref="IncrementalHash"/>
/// instances consume the same buffer in one streaming read — three passes
/// over a multi-GiB file would be three times the I/O for no reason.
/// </para>
/// <para>
/// <b>Defensive PE parsing.</b> Bug-bounty samples are often deliberately
/// malformed. A truncated header, unsupported magic or garbage section
/// table makes <see cref="PEReader"/> throw; the adapter catches it,
/// records the error in <see cref="HashMetadataResult.PeParseError"/>, and
/// still returns success. Only I/O or permission errors on the file
/// itself cause the adapter to fail.
/// </para>
/// <para>
/// <b>Preflight is advisory.</b> <see cref="RunAsync"/> re-checks size and
/// readability so a caller invoking it directly (tests, future runners)
/// still gets a consistent error.
/// </para>
/// </remarks>
public sealed class HashMetadataAdapter : IToolAdapter
{
    private const int CopyBufferSize = 1 << 20; // 1 MiB

    private readonly ResearchSettings settings;
    private readonly IResearchSettingsAccessor? accessor;

    /// <summary>Create an adapter rooted at the given settings.</summary>
    public HashMetadataAdapter(ResearchSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        this.settings = settings;
        this.accessor = null;
    }

    /// <summary>Create an adapter rooted at <see cref="ResearchSettings.Default"/>.</summary>
    public HashMetadataAdapter() : this(ResearchSettings.Default) { }

    /// <summary>
    /// R-06: accessor-backed construction. Each <see cref="RunAsync"/> call
    /// loads a fresh effective-settings snapshot so overlay changes to
    /// <c>MaxAdapterInputBytes</c> reach the input-size check without a
    /// process restart. Accessor Fail (malformed overlay, locked file,
    /// cancellation) propagates to the caller unchanged — never a silent
    /// fall-back to <see cref="ResearchSettings.Default"/>.
    /// </summary>
    internal HashMetadataAdapter(IResearchSettingsAccessor accessor)
    {
        ArgumentNullException.ThrowIfNull(accessor);
        this.settings = ResearchSettings.Default;
        this.accessor = accessor;
    }

    /// <inheritdoc />
    public ToolMetadata Metadata { get; } = new(
        Id: "hash-metadata",
        DisplayName: "File Hash & Metadata",
        Version: "1.0.0",
        Side: "host",
        License: null,
        Verification: null,
        Capabilities: ["sha256", "sha1", "md5", "file-size", "mtime", "pe-metadata"]);

    /// <inheritdoc />
    public Task<ApiResponse<AdapterPreflightResult>> PreflightAsync(AdapterInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        cancellationToken.ThrowIfCancellationRequested();

        List<AdapterPreflightFinding> findings = [];
        FileInfo? info = TryStat(input.TargetPath, findings);
        if (info is not null) CheckSize(info, findings);
        if (info is not null) CheckReadable(info, findings);

        bool ready = true;
        foreach (AdapterPreflightFinding f in findings)
            if (f.Severity == ValidationSeverity.Error) { ready = false; break; }

        return Task.FromResult(ApiResponse<AdapterPreflightResult>.Ok(
            new AdapterPreflightResult(ready, findings)));
    }

    /// <inheritdoc />
    public async Task<ApiResponse<AdapterOutput>> RunAsync(AdapterInput input, string runDir, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (string.IsNullOrEmpty(runDir))
            return ApiResponse<AdapterOutput>.Fail(
                "adapter.hashMetadata.runDir.required: runDir must be a non-empty path.",
                kind: ApiErrorKind.InvalidArgument);

        // R-06: Load the per-operation effective settings so the cap
        // check reads the current on-disk overlay, never a stale
        // frozen snapshot. Accessor failure propagates — never a
        // silent fall-back to ResearchSettings.Default.
        ResearchSettings operationSettings;
        if (accessor is not null)
        {
            ApiResponse<ResearchSettings> snap = await accessor.GetCurrentAsync(cancellationToken).ConfigureAwait(false);
            if (!snap.Success || snap.Data is null)
                return ApiResponse<AdapterOutput>.Fail(snap.Error!, kind: snap.ErrorKind, exception: snap.Exception);
            operationSettings = snap.Data;
        }
        else
        {
            operationSettings = settings;
        }

        // Defence in depth: re-check what Preflight checked.
        if (!File.Exists(input.TargetPath))
            return ApiResponse<AdapterOutput>.Fail(
                $"adapter.hashMetadata.target.notFound: '{input.TargetPath}' does not exist.",
                kind: ApiErrorKind.NotFound);
        FileInfo info = new(input.TargetPath);
        if (info.Length > operationSettings.Limits.MaxAdapterInputBytes)
            return ApiResponse<AdapterOutput>.Fail(
                $"adapter.hashMetadata.target.oversize: '{input.TargetPath}' is {info.Length} bytes; limit is {operationSettings.Limits.MaxAdapterInputBytes}.",
                kind: ApiErrorKind.InvalidState);

        Directory.CreateDirectory(runDir);

        cancellationToken.ThrowIfCancellationRequested();
        HashResult hashes;
        bool isPe;
        try
        {
            (hashes, isPe) = await ComputeHashesAsync(info.FullName, cancellationToken).ConfigureAwait(false);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ApiResponse<AdapterOutput>.Fail(
                $"adapter.hashMetadata.target.accessDenied: '{input.TargetPath}': {ex.Message}",
                kind: ApiErrorKind.AccessDenied, exception: ex);
        }
        catch (IOException ex)
        {
            return ApiResponse<AdapterOutput>.Fail(
                $"adapter.hashMetadata.target.ioError: '{input.TargetPath}': {ex.Message}",
                kind: ApiErrorKind.OperationFailed, exception: ex);
        }

        PeMetadata pe = isPe ? ReadPeMetadata(info.FullName) : PeMetadata.NotPe;

        HashMetadataResult payload = new()
        {
            InputPath = info.FullName,
            InputSha256 = hashes.Sha256,
            Sha256 = hashes.Sha256,
            Sha1 = hashes.Sha1,
            Md5 = hashes.Md5,
            SizeBytes = info.Length,
            MtimeUtc = info.LastWriteTimeUtc.ToString("O", CultureInfo.InvariantCulture),
            Attributes = DescribeAttributes(info.Attributes),
            IsPe = isPe,
            PeFormat = pe.Format,
            Machine = pe.Machine,
            Subsystem = pe.Subsystem,
            EntryPoint = pe.EntryPoint,
            TimeDateStamp = pe.TimeDateStamp,
            PeParseError = pe.ParseError,
        };

        const string ArtifactRelPath = "hash-metadata.json";
        string artifactFullPath = Path.Combine(runDir, ArtifactRelPath);
        byte[] payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload, AdapterJsonContext.Default.HashMetadataResult);
        await File.WriteAllBytesAsync(artifactFullPath, payloadBytes, cancellationToken).ConfigureAwait(false);

        string artifactSha256 = Convert.ToHexString(SHA256.HashData(payloadBytes)).ToLowerInvariant();

        CollectedArtifact artifact = new(
            RelativePath: ArtifactRelPath,
            Sha256: artifactSha256,
            SizeBytes: payloadBytes.LongLength,
            CollectedAtUtc: DateTimeOffset.UtcNow,
            ContentType: "application/json");

        Dictionary<string, string> adapterMetadata = new(StringComparer.Ordinal)
        {
            ["target.path"] = info.FullName,
            ["target.sha256"] = hashes.Sha256,
            ["target.sizeBytes"] = info.Length.ToString(CultureInfo.InvariantCulture),
            ["target.isPe"] = isPe ? "true" : "false",
        };
        if (pe.Format is not null) adapterMetadata["target.peFormat"] = pe.Format;

        return ApiResponse<AdapterOutput>.Ok(new AdapterOutput([artifact], adapterMetadata));
    }

    /// <inheritdoc />
    public Task<ApiResponse<AdapterOutput>> CollectAsync(AdapterOutput runOutput, string runDir, CancellationToken cancellationToken)
    {
        // Host adapter: Run already wrote the artifact. Pass through.
        _ = runDir;
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(runOutput);
        return Task.FromResult(ApiResponse<AdapterOutput>.Ok(runOutput));
    }

    /// <inheritdoc />
    public Task<ApiResponse<AdapterOutput>> SanitizeAsync(AdapterOutput artifacts, string runDir, CancellationToken cancellationToken)
    {
        // Hashes and format metadata expose nothing sensitive.
        _ = runDir;
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(artifacts);
        return Task.FromResult(ApiResponse<AdapterOutput>.Ok(artifacts));
    }

    /// <inheritdoc />
    public Task<ApiResponse> CleanupAsync(string runDir, CancellationToken cancellationToken)
    {
        // No persistent state outside runDir; the bundle writer owns runDir.
        _ = runDir;
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(ApiResponse.Ok());
    }

    private FileInfo? TryStat(string targetPath, List<AdapterPreflightFinding> findings)
    {
        if (string.IsNullOrEmpty(targetPath))
        {
            findings.Add(new AdapterPreflightFinding(
                "target.required", "input.targetPath must be a non-empty path.", ValidationSeverity.Error));
            return null;
        }
        try
        {
            if (Directory.Exists(targetPath))
            {
                findings.Add(new AdapterPreflightFinding(
                    "target.isDirectory", $"'{targetPath}' is a directory; this adapter hashes a single file.", ValidationSeverity.Error));
                return null;
            }
            FileInfo info = new(targetPath);
            if (!info.Exists)
            {
                findings.Add(new AdapterPreflightFinding(
                    "target.notFound", $"'{targetPath}' does not exist.", ValidationSeverity.Error));
                return null;
            }
            return info;
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException)
        {
            findings.Add(new AdapterPreflightFinding(
                "target.pathInvalid", $"'{targetPath}' is not a valid path: {ex.Message}", ValidationSeverity.Error));
            return null;
        }
    }

    private void CheckSize(FileInfo info, List<AdapterPreflightFinding> findings)
    {
        long cap = settings.Limits.MaxAdapterInputBytes;
        if (info.Length > cap)
            findings.Add(new AdapterPreflightFinding(
                "target.oversize",
                $"'{info.FullName}' is {info.Length} bytes; limit is {cap}. Raise MaxAdapterInputBytes if this is intentional.",
                ValidationSeverity.Error));
    }

    private static void CheckReadable(FileInfo info, List<AdapterPreflightFinding> findings)
    {
        try
        {
            using FileStream fs = info.Open(FileMode.Open, FileAccess.Read, FileShare.Read);
            _ = fs;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            findings.Add(new AdapterPreflightFinding(
                "target.unreadable",
                $"'{info.FullName}' cannot be opened for reading: {ex.Message}",
                ValidationSeverity.Error));
        }
    }

    private static async Task<(HashResult Hashes, bool IsPe)> ComputeHashesAsync(string path, CancellationToken cancellationToken)
    {
        using FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferSize, useAsync: true);
        using IncrementalHash sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using IncrementalHash sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        using IncrementalHash md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);

        byte[] buffer = new byte[CopyBufferSize];
        bool isPe = false;
        int totalRead = 0;
        int read;
        while ((read = await fs.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (totalRead == 0 && read >= 2) isPe = buffer[0] == (byte)'M' && buffer[1] == (byte)'Z';
            sha256.AppendData(buffer, 0, read);
            sha1.AppendData(buffer, 0, read);
            md5.AppendData(buffer, 0, read);
            totalRead += read;
            cancellationToken.ThrowIfCancellationRequested();
        }

        return (
            new HashResult(
                Sha256: Convert.ToHexString(sha256.GetHashAndReset()).ToLowerInvariant(),
                Sha1: Convert.ToHexString(sha1.GetHashAndReset()).ToLowerInvariant(),
                Md5: Convert.ToHexString(md5.GetHashAndReset()).ToLowerInvariant()),
            isPe);
    }

    private static PeMetadata ReadPeMetadata(string path)
    {
        try
        {
            using FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using PEReader reader = new(fs, PEStreamOptions.LeaveOpen);
            PEHeaders headers = reader.PEHeaders;
            if (headers.PEHeader is null || headers.CoffHeader is null)
                return new PeMetadata(null, null, null, null, null, "PE header missing.");

            string format = headers.PEHeader.Magic switch
            {
                PEMagic.PE32 => "PE32",
                PEMagic.PE32Plus => "PE32+",
                _ => "unknown",
            };
            return new PeMetadata(
                Format: format,
                Machine: headers.CoffHeader.Machine.ToString(),
                Subsystem: headers.PEHeader.Subsystem.ToString(),
                EntryPoint: headers.PEHeader.AddressOfEntryPoint,
                TimeDateStamp: headers.CoffHeader.TimeDateStamp,
                ParseError: null);
        }
        catch (Exception ex) when (ex is BadImageFormatException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return new PeMetadata(null, null, null, null, null, ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static IReadOnlyList<string> DescribeAttributes(FileAttributes attributes)
    {
        List<string> names = [];
        foreach (FileAttributes flag in Enum.GetValues<FileAttributes>())
        {
            if (flag == 0) continue;
            if ((attributes & flag) == flag) names.Add(flag.ToString());
        }
        return names;
    }

    private readonly record struct HashResult(string Sha256, string Sha1, string Md5);

    private readonly record struct PeMetadata(
        string? Format,
        string? Machine,
        string? Subsystem,
        int? EntryPoint,
        int? TimeDateStamp,
        string? ParseError)
    {
        public static PeMetadata NotPe { get; } = new(null, null, null, null, null, null);
    }
}
