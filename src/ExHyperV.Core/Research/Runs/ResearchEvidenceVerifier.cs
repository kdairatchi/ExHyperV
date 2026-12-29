using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <inheritdoc />
public sealed class ResearchEvidenceVerifier : IResearchEvidenceVerifier
{
    private const string ManifestSha256FileName = ResearchEvidenceBundleWriter.ManifestSha256FileName;
    private const string WritingSuffix = ResearchEvidenceBundleWriter.WritingSuffix;

    /// <inheritdoc />
    public async Task<ApiResponse<BundleVerificationResult>> VerifyAsync(
        string bundlePath,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(bundlePath))
            return ApiResponse<BundleVerificationResult>.Fail(
                "bundle.verifier.path.required: bundlePath must be a non-empty path.",
                kind: ApiErrorKind.InvalidArgument);
        if (!Directory.Exists(bundlePath))
            return ApiResponse<BundleVerificationResult>.Fail(
                $"bundle.verifier.path.notFound: '{bundlePath}' does not exist.",
                kind: ApiErrorKind.NotFound);

        List<BundleProblem> problems = [];
        List<string> incomplete = [];
        List<string> extras = [];
        string manifestPath = Path.Combine(bundlePath, ManifestSha256FileName);

        // Crash-mid-write detection: any .writing file is a hard fail.
        foreach (string writing in Directory.EnumerateFiles(bundlePath, "*" + WritingSuffix, SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(bundlePath, writing).Replace('\\', '/');
            incomplete.Add(rel);
            problems.Add(new BundleProblem(
                "bundle.incomplete",
                $"'{rel}' is a .writing file; the bundle was interrupted before commit.",
                ValidationSeverity.Error));
        }

        if (!File.Exists(manifestPath))
        {
            problems.Add(new BundleProblem(
                "bundle.missingManifest",
                $"'{ManifestSha256FileName}' is absent; the bundle was not committed.",
                ValidationSeverity.Error));
            return ApiResponse<BundleVerificationResult>.Ok(new BundleVerificationResult(false, [], problems)
            {
                IncompleteFiles = incomplete,
                ExtraFiles = extras,
            });
        }

        string[] lines;
        try
        {
            lines = await File.ReadAllLinesAsync(manifestPath, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException ex)
        {
            problems.Add(new BundleProblem(
                "bundle.manifestCorrupt",
                $"'{ManifestSha256FileName}' could not be read: {ex.Message}",
                ValidationSeverity.Error));
            return ApiResponse<BundleVerificationResult>.Ok(new BundleVerificationResult(false, [], problems)
            {
                IncompleteFiles = incomplete,
                ExtraFiles = extras,
            });
        }

        List<BundleFileCheck> checks = [];
        HashSet<string> listed = new(StringComparer.Ordinal);

        foreach (string raw in lines)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            // sha256sum format: 64 hex + two spaces + relpath
            int sep = raw.IndexOf("  ", StringComparison.Ordinal);
            if (sep != 64 || raw.Length <= sep + 2)
            {
                problems.Add(new BundleProblem(
                    "bundle.manifestCorrupt",
                    $"'{ManifestSha256FileName}' has an unparseable line: '{(raw.Length > 80 ? raw[..80] + "..." : raw)}'",
                    ValidationSeverity.Error));
                return ApiResponse<BundleVerificationResult>.Ok(new BundleVerificationResult(false, [], problems)
                {
                    IncompleteFiles = incomplete,
                    ExtraFiles = extras,
                });
            }
            string expected = raw[..64];
            string rel = raw[(sep + 2)..];
            if (!IsLowercaseHex(expected))
            {
                problems.Add(new BundleProblem(
                    "bundle.manifestCorrupt",
                    $"'{ManifestSha256FileName}' has a non-hex hash: '{expected}'",
                    ValidationSeverity.Error));
                return ApiResponse<BundleVerificationResult>.Ok(new BundleVerificationResult(false, [], problems)
                {
                    IncompleteFiles = incomplete,
                    ExtraFiles = extras,
                });
            }
            listed.Add(rel);

            string absolute = Path.Combine(bundlePath, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(absolute))
            {
                checks.Add(new BundleFileCheck(rel, expected, null, BundleFileStatus.Missing));
                problems.Add(new BundleProblem(
                    "bundle.fileRemoved",
                    $"'{rel}' is listed in the manifest but not present on disk.",
                    ValidationSeverity.Error));
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            string actual = await HashFileAsync(absolute, cancellationToken).ConfigureAwait(false);
            if (string.Equals(actual, expected, StringComparison.Ordinal))
            {
                checks.Add(new BundleFileCheck(rel, expected, actual, BundleFileStatus.Match));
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

        // Any reparse point (junction or symlink) under the bundle is an
        // integrity error, not a benign extra: it can hash content that
        // lives outside the bundle. Flag these first so subsequent extra
        // enumeration does not also list them.
        HashSet<string> flaggedReparse = new(StringComparer.Ordinal);
        foreach (string dir in Directory.EnumerateDirectories(bundlePath, "*", SearchOption.AllDirectories))
        {
            if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0) continue;
            string rel = Path.GetRelativePath(bundlePath, dir).Replace('\\', '/');
            flaggedReparse.Add(rel);
            problems.Add(new BundleProblem(
                "bundle.unsafeLink",
                $"'{rel}' is a reparse point (junction or symlink). Reparse points are not permitted inside a committed bundle.",
                ValidationSeverity.Error));
        }

        // Extra files = present on disk, not listed, not the manifest itself, not a .writing file, not under a flagged reparse point.
        foreach (string filePath in Directory.EnumerateFiles(bundlePath, "*", SearchOption.AllDirectories))
        {
            if (filePath.EndsWith(WritingSuffix, StringComparison.Ordinal)) continue;
            string rel = Path.GetRelativePath(bundlePath, filePath).Replace('\\', '/');
            if (string.Equals(rel, ManifestSha256FileName, StringComparison.Ordinal)) continue;
            if (listed.Contains(rel)) continue;
            if (IsUnderFlaggedReparse(rel, flaggedReparse)) continue;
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

    private static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] bytes = await SHA256.HashDataAsync(fs, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static bool IsUnderFlaggedReparse(string rel, HashSet<string> flagged)
    {
        foreach (string f in flagged)
        {
            if (rel.StartsWith(f + "/", StringComparison.Ordinal)) return true;
        }
        return false;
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
