using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <inheritdoc />
public sealed class ResearchEvidenceBundleWriter : IResearchEvidenceBundleWriter
{
    /// <summary>File name of the evidence manifest, directly under the bundle root.</summary>
    public const string EvidenceManifestFileName = "evidence-manifest.json";

    /// <summary>File name of the redaction record, directly under the bundle root.</summary>
    public const string RedactionFileName = "redaction.json";

    /// <summary>File name of the sha256sum manifest; its presence is the commit-point.</summary>
    public const string ManifestSha256FileName = "manifest.sha256";

    /// <summary>Suffix appended during writes; a <c>.writing</c> file is a crashed write.</summary>
    public const string WritingSuffix = ".writing";

    private const string ArtifactsSubdir = "artifacts";

    /// <inheritdoc />
    public async Task<ApiResponse> FinalizeAsync(
        string bundleRoot,
        ResearchRunCompletion completion,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(bundleRoot))
            return ApiResponse.Fail(
                "bundle.writer.bundleRoot.required: bundleRoot must be a non-empty path.",
                kind: ApiErrorKind.InvalidArgument);
        ArgumentNullException.ThrowIfNull(completion);
        if (!Directory.Exists(bundleRoot))
            return ApiResponse.Fail(
                $"bundle.writer.bundleRoot.notFound: '{bundleRoot}' does not exist.",
                kind: ApiErrorKind.NotFound);

        string manifestSha256Path = Path.Combine(bundleRoot, ManifestSha256FileName);
        if (File.Exists(manifestSha256Path))
            return ApiResponse.Fail(
                $"bundle.writer.alreadyCommitted: '{manifestSha256Path}' exists; bundles are immutable. Use a new runId for a re-run.",
                kind: ApiErrorKind.Conflict);

        // Scan for any left-over .writing files from an earlier crashed attempt.
        foreach (string stray in Directory.EnumerateFiles(bundleRoot, "*" + WritingSuffix, SearchOption.AllDirectories))
        {
            try { File.Delete(stray); } catch { /* best-effort cleanup */ }
        }

        // Refuse to commit when the artifacts subtree contains any reparse
        // point (junction / symlink). A linked directory can hash content
        // that lives outside the bundle, or trick post-hoc verification by
        // retargeting. See GLOSSARY.md — Evidence integrity.
        string artifactsSubtree = Path.Combine(bundleRoot, ArtifactsSubdir);
        if (Directory.Exists(artifactsSubtree))
        {
            foreach (string path in EnumeratePathsUnder(artifactsSubtree))
            {
                if (HasReparsePoint(path))
                    return ApiResponse.Fail(
                        $"bundle.writer.artifact.unsafeLink: '{Path.GetRelativePath(bundleRoot, path).Replace('\\', '/')}' is a reparse point (junction or symlink). Reparse points are refused inside the artifacts subtree.",
                        kind: ApiErrorKind.InvalidArgument);
            }
        }

        List<string> filesThisCallCreated = [];
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Build evidence-manifest.json from the completion and the artifacts on disk.
            ApiResponse<EvidenceManifest> manifestResult = await BuildEvidenceManifestAsync(bundleRoot, completion, cancellationToken).ConfigureAwait(false);
            if (!manifestResult.Success)
                return ApiResponse.Fail(manifestResult.Error!, kind: manifestResult.ErrorKind);

            // Validate artifact paths before writing anything — path escapes are refused.
            foreach (EvidenceAdapterRecord adapter in manifestResult.Data!.Adapters)
            {
                foreach (EvidenceArtifactRecord art in adapter.Artifacts)
                {
                    if (!IsSafeRelativePath(art.RelativePath))
                        return ApiResponse.Fail(
                            $"bundle.writer.artifactPath.unsafe: '{art.RelativePath}' escapes the bundle root or uses absolute/UNC form.",
                            kind: ApiErrorKind.InvalidArgument);
                }
            }

            RedactionRecord redaction = BuildRedactionRecord(completion);

            string evidenceManifestPath = Path.Combine(bundleRoot, EvidenceManifestFileName);
            string redactionPath = Path.Combine(bundleRoot, RedactionFileName);

            await WriteJsonAtomicAsync(evidenceManifestPath, manifestResult.Data,
                EvidenceJsonContext.Default.EvidenceManifest, filesThisCallCreated, cancellationToken).ConfigureAwait(false);
            await WriteJsonAtomicAsync(redactionPath, redaction,
                EvidenceJsonContext.Default.RedactionRecord, filesThisCallCreated, cancellationToken).ConfigureAwait(false);

            // Compute manifest.sha256 LAST — over everything except itself and the .writing file.
            await WriteManifestSha256Async(bundleRoot, manifestSha256Path, filesThisCallCreated, cancellationToken).ConfigureAwait(false);

            // Successful commit: no rollback needed.
            filesThisCallCreated.Clear();
            return ApiResponse.Ok();
        }
        catch (OperationCanceledException)
        {
            RollbackFiles(filesThisCallCreated);
            throw;
        }
        catch (Exception ex)
        {
            RollbackFiles(filesThisCallCreated);
            return ApiResponse.Fail(
                $"bundle.writer.finalize.failed: {ex.GetType().Name}: {ex.Message}",
                kind: ApiErrorKind.OperationFailed, exception: ex);
        }
    }

    private static async Task<ApiResponse<EvidenceManifest>> BuildEvidenceManifestAsync(
        string bundleRoot,
        ResearchRunCompletion completion,
        CancellationToken cancellationToken)
    {
        List<EvidenceAdapterRecord> adapters = [];
        foreach (AdapterRunRecord record in completion.AdapterRecords)
        {
            List<EvidencePhaseRecord> phases = [];
            foreach (AdapterPhaseRecord phase in record.PhaseRecords)
            {
                phases.Add(new EvidencePhaseRecord
                {
                    Phase = phase.Phase,
                    StepId = phase.StepId,
                    Succeeded = phase.Succeeded,
                    ErrorCode = phase.ErrorCode,
                    ErrorMessage = phase.ErrorMessage,
                });
            }

            // Rehash on-disk artifacts. The adapter's own report may be stale
            // if the sanitise phase replaced them — trust the disk.
            string adapterDir = Path.Combine(bundleRoot, ArtifactsSubdir, record.AdapterId);
            List<EvidenceArtifactRecord> artifacts = [];
            if (Directory.Exists(adapterDir))
            {
                foreach (string filePath in Directory.EnumerateFiles(adapterDir, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
                {
                    if (filePath.EndsWith(WritingSuffix, StringComparison.Ordinal)) continue;
                    cancellationToken.ThrowIfCancellationRequested();

                    string relative = Path.GetRelativePath(bundleRoot, filePath).Replace('\\', '/');
                    FileInfo info = new(filePath);
                    string sha = await HashFileAsync(filePath, cancellationToken).ConfigureAwait(false);

                    // Prefer the adapter's reported ContentType/CollectedAtUtc if available,
                    // otherwise fall back to disk-derived values.
                    CollectedArtifact? reported = FindReportedArtifact(record, relative);
                    artifacts.Add(new EvidenceArtifactRecord
                    {
                        RelativePath = relative,
                        Sha256 = sha,
                        SizeBytes = info.Length,
                        CollectedAtUtc = (reported?.CollectedAtUtc ?? new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero))
                            .UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                        ContentType = reported?.ContentType,
                        FromPhase = FindLastSuccessfulProducingPhase(record) ?? "unknown",
                    });
                }
            }

            adapters.Add(new EvidenceAdapterRecord
            {
                AdapterId = record.AdapterId,
                DisplayName = record.Metadata.DisplayName,
                Version = record.Metadata.Version,
                Side = record.Metadata.Side,
                Phases = phases,
                Artifacts = artifacts,
            });
        }

        return ApiResponse<EvidenceManifest>.Ok(new EvidenceManifest
        {
            SchemaVersion = EvidenceManifest.ExpectedSchemaVersion,
            RunId = completion.RunId,
            WrittenAtUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            FinalState = completion.FinalState,
            Adapters = adapters,
        });
    }

    private static CollectedArtifact? FindReportedArtifact(AdapterRunRecord record, string bundleRelPath)
    {
        string wanted = "artifacts/" + record.AdapterId + "/";
        if (!bundleRelPath.StartsWith(wanted, StringComparison.Ordinal)) return null;
        string adapterRel = bundleRelPath[wanted.Length..];
        foreach (AdapterPhaseRecord phase in record.PhaseRecords)
        {
            if (phase.Output is null) continue;
            foreach (CollectedArtifact art in phase.Output.Artifacts)
            {
                if (string.Equals(art.RelativePath, adapterRel, StringComparison.Ordinal)) return art;
            }
        }
        return null;
    }

    private static string? FindLastSuccessfulProducingPhase(AdapterRunRecord record)
    {
        string? last = null;
        foreach (AdapterPhaseRecord phase in record.PhaseRecords)
        {
            if (phase.Succeeded && phase.Output is not null && phase.Output.Artifacts.Count > 0)
                last = phase.Phase;
        }
        return last;
    }

    private static RedactionRecord BuildRedactionRecord(ResearchRunCompletion completion)
    {
        List<RedactionAdapterNote> notes = [];
        foreach (AdapterRunRecord record in completion.AdapterRecords)
        {
            AdapterPhaseRecord? sanitize = record.PhaseRecords.LastOrDefault(p => string.Equals(p.Phase, "sanitize", StringComparison.Ordinal));
            if (sanitize is null) continue;

            AdapterPhaseRecord? prevProducing = null;
            foreach (AdapterPhaseRecord p in record.PhaseRecords)
            {
                if (ReferenceEquals(p, sanitize)) break;
                if (p.Output is not null) prevProducing = p;
            }

            int before = prevProducing?.Output?.Artifacts.Count ?? 0;
            int after = sanitize.Output?.Artifacts.Count ?? 0;

            notes.Add(new RedactionAdapterNote
            {
                AdapterId = record.AdapterId,
                SanitizeStepId = sanitize.StepId,
                ArtifactsBefore = before,
                ArtifactsAfter = after,
                Diff = [],
            });
        }

        return new RedactionRecord
        {
            SchemaVersion = RedactionRecord.ExpectedSchemaVersion,
            WrittenAtUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            PolicyEngineActive = false,
            Policies = [],
            AdapterNotes = notes,
        };
    }

    private static async Task WriteJsonAtomicAsync<T>(
        string finalPath, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo,
        List<string> createdPaths, CancellationToken cancellationToken)
    {
        string writingPath = finalPath + WritingSuffix;
        await using (FileStream fs = new(writingPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            createdPaths.Add(writingPath);
            await JsonSerializer.SerializeAsync(fs, value, typeInfo, cancellationToken).ConfigureAwait(false);
        }
        File.Move(writingPath, finalPath);
        createdPaths.Remove(writingPath);
        createdPaths.Add(finalPath);
    }

    private static async Task WriteManifestSha256Async(
        string bundleRoot, string manifestSha256Path, List<string> createdPaths, CancellationToken cancellationToken)
    {
        List<(string RelPath, string Sha256)> entries = [];
        foreach (string filePath in Directory.EnumerateFiles(bundleRoot, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(filePath, manifestSha256Path, StringComparison.Ordinal)) continue;
            if (filePath.EndsWith(WritingSuffix, StringComparison.Ordinal)) continue;
            string rel = Path.GetRelativePath(bundleRoot, filePath).Replace('\\', '/');
            if (string.Equals(rel, ManifestSha256FileName, StringComparison.Ordinal)) continue;
            string sha = await HashFileAsync(filePath, cancellationToken).ConfigureAwait(false);
            entries.Add((rel, sha));
        }

        entries.Sort((a, b) => string.CompareOrdinal(a.RelPath, b.RelPath));

        StringBuilder sb = new();
        foreach ((string rel, string sha) in entries)
        {
            sb.Append(sha).Append("  ").Append(rel).Append('\n');
        }

        string writingPath = manifestSha256Path + WritingSuffix;
        await File.WriteAllTextAsync(writingPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken).ConfigureAwait(false);
        createdPaths.Add(writingPath);
        File.Move(writingPath, manifestSha256Path);
        createdPaths.Remove(writingPath);
        createdPaths.Add(manifestSha256Path);
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using FileStream fs = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        byte[] bytes = await SHA256.HashDataAsync(fs, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static bool IsSafeRelativePath(string relativePath)
    {
        if (string.IsNullOrEmpty(relativePath)) return false;
        if (Path.IsPathRooted(relativePath)) return false;
        string normalised = relativePath.Replace('\\', '/');
        if (normalised.Contains("/../", StringComparison.Ordinal)) return false;
        if (normalised.StartsWith("../", StringComparison.Ordinal)) return false;
        if (normalised.EndsWith("/..", StringComparison.Ordinal)) return false;
        if (string.Equals(normalised, "..", StringComparison.Ordinal)) return false;
        return true;
    }

    private static bool HasReparsePoint(string path)
    {
        try { return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0; }
        catch { return false; }
    }

    private static IEnumerable<string> EnumeratePathsUnder(string root)
    {
        foreach (string dir in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
            yield return dir;
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            yield return file;
    }

    private static void RollbackFiles(IEnumerable<string> paths)
    {
        foreach (string p in paths)
        {
            try { if (File.Exists(p)) File.Delete(p); } catch { /* best-effort */ }
        }
    }
}
