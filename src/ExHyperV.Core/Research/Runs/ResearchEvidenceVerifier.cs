using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <inheritdoc />
public sealed class ResearchEvidenceVerifier : IResearchEvidenceVerifier
{
    private const string ManifestSha256FileName = ResearchEvidenceBundleWriter.ManifestSha256FileName;

    private readonly Func<string, bool> entryExists;
    private readonly Func<string, Stream> openEntry;

    /// <summary>Creates a verifier that reads entries from the host filesystem.</summary>
    public ResearchEvidenceVerifier()
        : this(File.Exists, path => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
    {
    }

    internal ResearchEvidenceVerifier(Func<string, bool> entryExists, Func<string, Stream> openEntry)
    {
        this.entryExists = entryExists;
        this.openEntry = openEntry;
    }

    /// <inheritdoc />
    public async Task<ApiResponse<BundleVerificationResult>> VerifyAsync(
        string bundlePath,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(bundlePath))
            return ApiResponse<BundleVerificationResult>.Fail(
                "bundle.verifier.path.required: bundlePath must be a non-empty path.",
                kind: ApiErrorKind.InvalidArgument);
        bundlePath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(bundlePath));
        var inventory = new SafeBundleInventory(bundlePath, cancellationToken);
        try
        {
            if (inventory.Inspect(bundlePath) is not FileAttributes attrs || (attrs & FileAttributes.Directory) == 0)
                return ApiResponse<BundleVerificationResult>.Fail(
                    $"bundle.verifier.path.notFound: '{bundlePath}' does not exist.",
                    kind: ApiErrorKind.NotFound);
            return await VerifyBundleAsync(bundlePath, inventory, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException ex) when (ReparsePointSafety.IsReparseRejection(ex))
        {
            return ApiResponse<BundleVerificationResult>.Ok(new BundleVerificationResult(false, [],
                [new BundleProblem(SafeBundleInventory.UnsafeLinkCode, ex.Message, ValidationSeverity.Error)]));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ApiResponse<BundleVerificationResult>.Fail(
                "bundle.verifier.accessDenied: could not safely inspect the evidence bundle.",
                kind: ApiErrorKind.AccessDenied, exception: ex);
        }
    }

    private async Task<ApiResponse<BundleVerificationResult>> VerifyBundleAsync(
        string bundlePath, SafeBundleInventory inventory, CancellationToken cancellationToken)
    {
        List<BundleProblem> problems = [];
        List<string> incomplete = [];
        List<string> extras = [];
        string manifestPath = Path.Combine(bundlePath, ManifestSha256FileName);
        bool hasManifest = inventory.IsFile(manifestPath);
        string[] lines = hasManifest
            ? await ReadManifestAsync(manifestPath, problems, cancellationToken).ConfigureAwait(false)
            : [];

        string rootPrefix = Path.EndsInDirectorySeparator(bundlePath)
            ? bundlePath
            : bundlePath + Path.DirectorySeparatorChar;
        StringComparison pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        List<(string Relative, string Absolute, string Expected)> entries = [];

        foreach (string raw in lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(raw)) continue;
            // sha256sum format: 64 hex + two spaces + relpath
            int sep = raw.IndexOf("  ", StringComparison.Ordinal);
            if (sep != 64 || raw.Length <= sep + 2)
            {
                problems.Add(new BundleProblem(
                    "bundle.manifestCorrupt",
                    $"'{ManifestSha256FileName}' has an unparseable line: '{(raw.Length > 80 ? raw[..80] + "..." : raw)}'",
                    ValidationSeverity.Error));
                break;
            }
            string expected = raw[..64];
            string rel = raw[(sep + 2)..];
            if (!IsLowercaseHex(expected))
            {
                problems.Add(new BundleProblem(
                    "bundle.manifestCorrupt",
                    $"'{ManifestSha256FileName}' has a non-hex hash: '{expected}'",
                    ValidationSeverity.Error));
                break;
            }
            string? absolute = ResolveEntry(rootPrefix, rel, pathComparison);
            if (absolute is null)
            {
                problems.Add(new BundleProblem(
                    "bundle.manifest.entryEscape",
                    "The checksum manifest contains an invalid bundle path.",
                    ValidationSeverity.Error));
                break;
            }
            entries.Add((rel, absolute, expected));
        }

        List<string> files;
        try
        {
            files = inventory.ReadFiles();
        }
        catch (IOException ex) when (ReparsePointSafety.IsReparseRejection(ex))
        {
            problems.Add(new BundleProblem(SafeBundleInventory.UnsafeLinkCode, ex.Message, ValidationSeverity.Error));
            return ApiResponse<BundleVerificationResult>.Ok(new BundleVerificationResult(false, [], problems));
        }
        foreach (string path in files.Where(SafeBundleInventory.IsWriting))
        {
            string rel = Path.GetRelativePath(bundlePath, path).Replace('\\', '/');
            incomplete.Add(rel);
            problems.Add(new BundleProblem(
                "bundle.incomplete",
                $"'{rel}' is a .writing file; the bundle was interrupted before commit.",
                ValidationSeverity.Error));
        }
        if (!hasManifest)
            problems.Add(new BundleProblem(
                "bundle.missingManifest",
                $"'{ManifestSha256FileName}' is absent; the bundle was not committed.",
                ValidationSeverity.Error));
        if (!hasManifest || problems.Any(p => p.Code is "bundle.manifestCorrupt" or "bundle.manifest.entryEscape"))
            return ApiResponse<BundleVerificationResult>.Ok(new BundleVerificationResult(false, [], problems)
            {
                IncompleteFiles = incomplete,
            });

        List<BundleFileCheck> checks = [];
        HashSet<string> listed = new(StringComparer.Ordinal);
        string innerPath = Path.Combine(bundlePath, ResearchEvidenceBundleWriter.EvidenceManifestFileName);
        Dictionary<string, string> expectedByPath = new(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);
        foreach (var entry in entries)
            expectedByPath.TryAdd(entry.Absolute, entry.Expected);
        EvidenceManifest? evidenceManifest = null;
        foreach (var (rel, absolute, expected) in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            listed.Add(rel.Replace('\\', '/'));
            // Reject a changed link before even the row's existence probe.
            inventory.Inspect(absolute);
            if (!entryExists(absolute))
            {
                checks.Add(new BundleFileCheck(rel, expected, null, BundleFileStatus.Missing));
                problems.Add(new BundleProblem(
                    "bundle.fileRemoved",
                    $"'{rel}' is listed in the manifest but not present on disk.",
                    ValidationSeverity.Error));
                continue;
            }

            inventory.RequireFile(absolute);
            await using Stream stream = openEntry(absolute);
            byte[] hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
            string actual = Convert.ToHexStringLower(hash);
            if (string.Equals(actual, expected, StringComparison.Ordinal))
            {
                checks.Add(new BundleFileCheck(rel, expected, actual, BundleFileStatus.Match));
                if (string.Equals(absolute, innerPath, pathComparison))
                    evidenceManifest = await ReadEvidenceManifestAsync(stream, problems, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                checks.Add(new BundleFileCheck(rel, expected, actual, BundleFileStatus.Mismatch));
                problems.Add(new BundleProblem(
                    "bundle.contentModified",
                    $"'{rel}' hashes to {actual} but manifest expected {expected}.",
                    ValidationSeverity.Error));
            }
        }

        if (evidenceManifest is not null)
            CrossCheckArtifacts(evidenceManifest, rootPrefix, pathComparison, expectedByPath, problems);
        if (!expectedByPath.ContainsKey(innerPath) && files.Any(path => string.Equals(path, innerPath, pathComparison)))
            problems.Add(new BundleProblem("bundle.manifest.innerUnlisted",
                "The evidence manifest is present without a corresponding checksum row.", ValidationSeverity.Error));

        foreach (string filePath in files)
        {
            if (SafeBundleInventory.IsWriting(filePath)) continue;
            string rel = Path.GetRelativePath(bundlePath, filePath).Replace('\\', '/');
            if (string.Equals(rel, ManifestSha256FileName, StringComparison.Ordinal)) continue;
            if (listed.Contains(rel)) continue;
            extras.Add(rel);
            problems.Add(new BundleProblem(
                "bundle.extraFile",
                $"'{rel}' is present in the bundle but not listed in '{ManifestSha256FileName}'. Legitimate post-write annotation, or a stale leftover.",
                ValidationSeverity.Warning));
        }

        bool verified = !problems.Any(p => p.Severity == ValidationSeverity.Error);
        return ApiResponse<BundleVerificationResult>.Ok(new BundleVerificationResult(verified, checks, problems)
        {
            IncompleteFiles = incomplete,
            ExtraFiles = extras,
        });
    }

    private static string? ResolveEntry(string rootPrefix, string relative, StringComparison pathComparison)
    {
        string[] segments = relative.Split('/', '\\');
        foreach (string segment in segments)
        {
            if (!IsPortableFileName(segment)) return null;
        }

        string normalized = string.Join(Path.DirectorySeparatorChar, segments);
        string absolute;
        try
        {
            absolute = Path.GetFullPath(normalized, rootPrefix);
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException)
        {
            return null;
        }

        return absolute.Length > rootPrefix.Length && absolute.StartsWith(rootPrefix, pathComparison)
            ? absolute
            : null;
    }

    internal static bool IsPortableFileName(string name)
    {
        if (name.Length == 0 || name[0] == ' ' || name[^1] is '.' or ' ')
            return false;
        foreach (char c in name)
        {
            if (char.IsControl(c) || c is '<' or '>' or ':' or '"' or '|' or '?' or '*')
                return false;
        }

        int extension = name.IndexOf('.');
        string stem = (extension < 0 ? name : name[..extension]).TrimEnd(' ').ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$")
            return false;
        return !(stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal)
                || stem.StartsWith("LPT", StringComparison.Ordinal))
            && stem[3] is (>= '1' and <= '9') or '\u00b9' or '\u00b2' or '\u00b3');
    }

    private static async Task<EvidenceManifest?> ReadEvidenceManifestAsync(
        Stream stream, List<BundleProblem> problems, CancellationToken cancellationToken)
    {
        try
        {
            stream.Position = 0;
            var manifest = await JsonSerializer.DeserializeAsync(
                stream, EvidenceJsonContext.Default.EvidenceManifest, cancellationToken).ConfigureAwait(false);
            if (manifest?.SchemaVersion == EvidenceManifest.ExpectedSchemaVersion && manifest.Adapters is not null)
                return manifest;
        }
        catch (JsonException)
        {
            // The outer checksum can match an invalid inner manifest.
        }

        problems.Add(new BundleProblem("bundle.manifest.innerCorrupt",
            "The evidence manifest could not be read as a supported artifact inventory.", ValidationSeverity.Error));
        return null;
    }

    private static void CrossCheckArtifacts(EvidenceManifest manifest, string rootPrefix, StringComparison pathComparison,
        Dictionary<string, string> expectedByPath, List<BundleProblem> problems)
    {
        foreach (EvidenceAdapterRecord adapter in manifest.Adapters)
        {
            if (adapter?.Artifacts is null)
            {
                problems.Add(new BundleProblem("bundle.manifest.innerCorrupt",
                    "The evidence manifest contains an invalid adapter inventory.", ValidationSeverity.Error));
                continue;
            }
            foreach (EvidenceArtifactRecord artifact in adapter.Artifacts)
            {
                if (artifact?.RelativePath is string relative &&
                    ResolveEntry(rootPrefix, relative, pathComparison) is string absolute &&
                    expectedByPath.TryGetValue(absolute, out string? checksum) &&
                    string.Equals(artifact.Sha256, checksum, StringComparison.Ordinal))
                    continue;

                problems.Add(new BundleProblem("bundle.manifest.artifactMismatch",
                    "An evidence artifact is missing from the checksum manifest or has a different digest.",
                    ValidationSeverity.Error));
            }
        }
    }

    private static async Task<string[]> ReadManifestAsync(
        string manifestPath, List<BundleProblem> problems, CancellationToken cancellationToken)
    {
        try
        {
            return await File.ReadAllLinesAsync(manifestPath, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            problems.Add(new BundleProblem(
                "bundle.manifestCorrupt",
                $"'{ManifestSha256FileName}' could not be read: {ex.Message}",
                ValidationSeverity.Error));
            return [];
        }
    }

    private static bool IsLowercaseHex(string s)
    {
        foreach (char c in s)
        {
            if (!(c is >= '0' and <= '9' or >= 'a' and <= 'f')) return false;
        }
        return true;
    }
}
