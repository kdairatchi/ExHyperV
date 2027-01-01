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

    private sealed record ArtifactStamp(long Length, DateTime LastWriteTimeUtc);
    private sealed record ArtifactDigest(string Sha256, ArtifactStamp Stamp);
    private sealed class ArtifactChangedException(string path) : IOException("An artifact changed during finalization.")
    {
        internal string ArtifactPath { get; } = path;
    }

    private readonly Func<string, IEnumerable<string>>? enumerate;
    private readonly Func<string, Stream> openFile;

    /// <summary>Creates a writer using the host filesystem.</summary>
    public ResearchEvidenceBundleWriter() : this(null) { }

    internal ResearchEvidenceBundleWriter(Func<string, IEnumerable<string>>? enumerate, Func<string, Stream>? openFile = null)
    {
        this.enumerate = enumerate;
        this.openFile = openFile ?? (path => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read));
    }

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
        bundleRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(bundleRoot));
        string manifestSha256Path = Path.Combine(bundleRoot, ManifestSha256FileName);
        var inventory = new SafeBundleInventory(bundleRoot, cancellationToken, enumerate: enumerate);
        List<string> filesThisCallCreated = [];
        try
        {
            if (inventory.Inspect(bundleRoot) is not FileAttributes attrs || (attrs & FileAttributes.Directory) == 0)
                return ApiResponse.Fail(
                    $"bundle.writer.bundleRoot.notFound: '{bundleRoot}' does not exist.",
                    kind: ApiErrorKind.NotFound);
            if (inventory.IsFile(manifestSha256Path))
                return ApiResponse.Fail(
                    $"bundle.writer.alreadyCommitted: '{manifestSha256Path}' exists; bundles are immutable. Use a new runId for a re-run.",
                    kind: ApiErrorKind.Conflict);

            List<string> files = inventory.ReadFiles();
            foreach (string stray in files.Where(SafeBundleInventory.IsWriting))
            {
                inventory.RequireFile(stray);
                try { File.Delete(stray); } catch (IOException) { /* best-effort cleanup */ }
                catch (UnauthorizedAccessException) { /* best-effort cleanup */ }
            }

            Dictionary<string, ArtifactDigest> digests = new(StringComparer.Ordinal);
            EvidenceManifest evidenceManifest = await BuildEvidenceManifestAsync(
                bundleRoot, completion, inventory, files, digests, cancellationToken).ConfigureAwait(false);

            // Validate artifact paths before writing anything — path escapes are refused.
            foreach (EvidenceAdapterRecord adapter in evidenceManifest.Adapters)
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

            await WriteJsonAtomicAsync(evidenceManifestPath, evidenceManifest,
                EvidenceJsonContext.Default.EvidenceManifest, inventory, filesThisCallCreated, cancellationToken).ConfigureAwait(false);
            await WriteJsonAtomicAsync(redactionPath, redaction,
                EvidenceJsonContext.Default.RedactionRecord, inventory, filesThisCallCreated, cancellationToken).ConfigureAwait(false);

            // Compute manifest.sha256 LAST — over everything except itself and the .writing file.
            string[] adapterPrefixes = completion.AdapterRecords
                .Select(record => SafeBundleInventory.AdapterPrefix(bundleRoot, record.AdapterId)).ToArray();
            await WriteManifestSha256Async(bundleRoot, manifestSha256Path, inventory,
                digests, adapterPrefixes, filesThisCallCreated, cancellationToken).ConfigureAwait(false);

            // Successful commit: no rollback needed.
            filesThisCallCreated.Clear();
            return ApiResponse.Ok();
        }
        catch (OperationCanceledException)
        {
            RollbackFiles(bundleRoot, filesThisCallCreated);
            throw;
        }
        catch (ArtifactChangedException ex)
        {
            RollbackFiles(bundleRoot, filesThisCallCreated);
            return ApiResponse.Fail(
                $"bundle.artifact.mutatedDuringCommit: '{Path.GetRelativePath(bundleRoot, ex.ArtifactPath)}' changed during finalization.",
                kind: ApiErrorKind.Conflict, exception: ex);
        }
        catch (IOException ex) when (ReparsePointSafety.IsReparseRejection(ex))
        {
            RollbackFiles(bundleRoot, filesThisCallCreated);
            return ApiResponse.Fail(
                $"{SafeBundleInventory.UnsafeLinkCode}: {ex.Message} (bundle.writer.artifact.unsafeLink)",
                kind: ApiErrorKind.InvalidArgument, exception: ex);
        }
        catch (Exception ex)
        {
            RollbackFiles(bundleRoot, filesThisCallCreated);
            return ApiResponse.Fail(
                $"bundle.writer.finalize.failed: {ex.GetType().Name}: {ex.Message}",
                kind: ApiErrorKind.OperationFailed, exception: ex);
        }
    }

    private async Task<EvidenceManifest> BuildEvidenceManifestAsync(
        string bundleRoot,
        ResearchRunCompletion completion,
        SafeBundleInventory inventory,
        IReadOnlyList<string> files,
        Dictionary<string, ArtifactDigest> digests,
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
            string adapterPrefix = SafeBundleInventory.AdapterPrefix(bundleRoot, record.AdapterId);
            List<EvidenceArtifactRecord> artifacts = [];
            foreach (string filePath in files.Where(path => SafeBundleInventory.IsUnder(path, adapterPrefix))
                         .OrderBy(path => path, StringComparer.Ordinal))
            {
                if (SafeBundleInventory.IsWriting(filePath)) continue;
                if (!digests.TryGetValue(filePath, out ArtifactDigest? digest))
                {
                    ArtifactStamp stamp = ReadArtifactStamp(filePath, inventory);
                    string sha = await HashFileAsync(filePath, cancellationToken).ConfigureAwait(false);
                    digest = new ArtifactDigest(sha, stamp);
                    RequireUnchangedArtifact(filePath, digest, inventory);
                    digests.Add(filePath, digest);
                }

                string relative = Path.GetRelativePath(bundleRoot, filePath).Replace('\\', '/');

                // Prefer the adapter's reported ContentType/CollectedAtUtc if available,
                // otherwise fall back to disk-derived values.
                CollectedArtifact? reported = FindReportedArtifact(record, relative);
                artifacts.Add(new EvidenceArtifactRecord
                {
                    RelativePath = relative,
                    Sha256 = digest.Sha256,
                    SizeBytes = digest.Stamp.Length,
                    CollectedAtUtc = (reported?.CollectedAtUtc ?? new DateTimeOffset(digest.Stamp.LastWriteTimeUtc, TimeSpan.Zero))
                        .UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                    ContentType = reported?.ContentType,
                    FromPhase = FindLastSuccessfulProducingPhase(record) ?? "unknown",
                });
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

        return new EvidenceManifest
        {
            SchemaVersion = EvidenceManifest.ExpectedSchemaVersion,
            RunId = completion.RunId,
            WrittenAtUtc = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            FinalState = completion.FinalState,
            Adapters = adapters,
        };
    }

    private static ArtifactStamp ReadArtifactStamp(string path, SafeBundleInventory inventory)
    {
        try
        {
            inventory.RequireFile(path);
            var file = new FileInfo(path);
            return new ArtifactStamp(file.Length, file.LastWriteTimeUtc);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new ArtifactChangedException(path);
        }
    }

    private static void RequireUnchangedArtifact(string path, ArtifactDigest digest, SafeBundleInventory inventory)
    {
        if (ReadArtifactStamp(path, inventory) != digest.Stamp)
            throw new ArtifactChangedException(path);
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
        SafeBundleInventory inventory, List<string> createdPaths, CancellationToken cancellationToken)
    {
        string writingPath = finalPath + WritingSuffix;
        inventory.Inspect(writingPath);
        await using (FileStream fs = new(writingPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            createdPaths.Add(writingPath);
            await JsonSerializer.SerializeAsync(fs, value, typeInfo, cancellationToken).ConfigureAwait(false);
        }
        inventory.RequireFile(writingPath);
        inventory.Inspect(finalPath);
        File.Move(writingPath, finalPath);
        createdPaths.Remove(writingPath);
        createdPaths.Add(finalPath);
    }

    private async Task WriteManifestSha256Async(
        string bundleRoot, string manifestSha256Path,
        SafeBundleInventory inventory, IReadOnlyDictionary<string, ArtifactDigest> digests,
        IReadOnlyList<string> adapterPrefixes, List<string> createdPaths, CancellationToken cancellationToken)
    {
        List<(string RelPath, string Sha256)> entries = [];
        HashSet<string> includedArtifacts = new(StringComparer.Ordinal);
        foreach (string filePath in inventory.ReadFiles())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(filePath, manifestSha256Path, StringComparison.Ordinal)) continue;
            if (SafeBundleInventory.IsWriting(filePath)) continue;
            string rel = Path.GetRelativePath(bundleRoot, filePath).Replace('\\', '/');
            if (string.Equals(rel, ManifestSha256FileName, StringComparison.Ordinal)) continue;
            if (digests.TryGetValue(filePath, out ArtifactDigest? artifact))
            {
                RequireUnchangedArtifact(filePath, artifact, inventory);
                entries.Add((rel, artifact.Sha256));
                includedArtifacts.Add(filePath);
                continue;
            }
            if (adapterPrefixes.Any(prefix => SafeBundleInventory.IsUnder(filePath, prefix)))
                throw new ArtifactChangedException(filePath);

            inventory.RequireFile(filePath);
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
        inventory.Inspect(writingPath);
        await using (FileStream stream = new(writingPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            createdPaths.Add(writingPath);
            await using StreamWriter writer = new(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await writer.WriteAsync(sb.ToString().AsMemory(), cancellationToken).ConfigureAwait(false);
        }
        foreach (var (path, digest) in digests)
        {
            if (!includedArtifacts.Contains(path)) throw new ArtifactChangedException(path);
            RequireUnchangedArtifact(path, digest, inventory);
        }
        if (adapterPrefixes.Count > 0)
        {
            foreach (string path in inventory.ReadFiles())
            {
                if (!SafeBundleInventory.IsWriting(path) && !includedArtifacts.Contains(path) &&
                    adapterPrefixes.Any(prefix => SafeBundleInventory.IsUnder(path, prefix)))
                    throw new ArtifactChangedException(path);
            }
        }

        inventory.RequireFile(writingPath);
        inventory.Inspect(manifestSha256Path);
        File.Move(writingPath, manifestSha256Path);
        createdPaths.Remove(writingPath);
        createdPaths.Add(manifestSha256Path);
    }

    private async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using Stream fs = openFile(path);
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

    private static void RollbackFiles(string bundleRoot, IEnumerable<string> paths)
    {
        var inventory = new SafeBundleInventory(bundleRoot, CancellationToken.None);
        foreach (string path in paths)
        {
            try
            {
                if (inventory.IsFile(path)) File.Delete(path);
            }
            catch (IOException) { /* best-effort */ }
            catch (UnauthorizedAccessException) { /* best-effort */ }
        }
    }
}
