using System;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <inheritdoc />
public sealed class ResearchEvidenceService : IResearchEvidenceService
{
    private readonly IResearchRunService runs;
    private readonly IResearchCompletionStore completions;
    private readonly IResearchEvidenceBundleWriter writer;
    private readonly IResearchEvidenceVerifier verifier;
    private readonly ResearchSettings settings;
    private readonly IResearchPathProbe pathProbe;

    /// <summary>Wires the evidence service to its persistence, writer, verifier, and settings.</summary>
    public ResearchEvidenceService(
        IResearchRunService runs,
        IResearchCompletionStore completions,
        IResearchEvidenceBundleWriter writer,
        IResearchEvidenceVerifier verifier,
        ResearchSettings settings)
        : this(runs, completions, writer, verifier, settings, ResearchPathProbe.Instance) { }

    internal ResearchEvidenceService(
        IResearchRunService runs,
        IResearchCompletionStore completions,
        IResearchEvidenceBundleWriter writer,
        IResearchEvidenceVerifier verifier,
        ResearchSettings settings,
        IResearchPathProbe pathProbe)
    {
        this.pathProbe = pathProbe;
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(completions);
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(verifier);
        ArgumentNullException.ThrowIfNull(settings);
        this.runs = runs;
        this.completions = completions;
        this.writer = writer;
        this.verifier = verifier;
        this.settings = settings;
    }

    /// <inheritdoc />
    public async Task<ApiResponse<FinalizationReceipt>> FinalizeAsync(string runId, CancellationToken cancellationToken = default)
    {
        ApiResponse<ResolvedResearchPath> resolvedId = ResearchIdentity.ResolveRun(settings, runId);
        if (!resolvedId.Success || resolvedId.Data is null)
            return ApiResponse<FinalizationReceipt>.Fail(resolvedId.Error!, kind: resolvedId.ErrorKind, exception: resolvedId.Exception);
        runId = resolvedId.Data.CanonicalId;

        // Authoritative run state from persisted store.
        ApiResponse<Run> runLoad = await runs.GetAsync(runId, cancellationToken).ConfigureAwait(false);
        if (!runLoad.Success || runLoad.Data is null)
            return ApiResponse<FinalizationReceipt>.Fail(runLoad.Error!, kind: runLoad.ErrorKind);
        Run run = runLoad.Data;

        if (run.State == RunState.Running)
            return ApiResponse<FinalizationReceipt>.Fail(
                $"evidence.finalize.runStillRunning: run '{runId}' is still Running; finalize is refused while execution is active.",
                kind: ApiErrorKind.InvalidState);

        if (run.State == RunState.Planned)
            return ApiResponse<FinalizationReceipt>.Fail(
                $"evidence.finalize.notTerminal: run '{runId}' is still Planned; finalize requires a terminal state.",
                kind: ApiErrorKind.InvalidState);

        string bundleRoot = resolvedId.Data.OwnedFolder;
        if (InspectBundleRoot(bundleRoot) is { } pathError)
            return ApiResponse<FinalizationReceipt>.Fail(
                pathError.Error!, kind: pathError.ErrorKind, exception: pathError.Exception);

        // Pre-check commit marker so we can report alreadyFinalized distinctly
        // from any downstream writer failure.
        string manifestSha256Path = Path.Combine(bundleRoot, ResearchEvidenceBundleWriter.ManifestSha256FileName);
        if (File.Exists(manifestSha256Path))
            return ApiResponse<FinalizationReceipt>.Fail(
                $"evidence.finalize.alreadyFinalized: bundle for run '{runId}' is already committed. Re-finalization is refused to protect the committed manifest.",
                kind: ApiErrorKind.Conflict);

        // Authoritative completion from persisted store — never trust the caller.
        ApiResponse<ResearchRunCompletion> completionLoad = await completions.GetAsync(runId, cancellationToken).ConfigureAwait(false);
        if (!completionLoad.Success && completionLoad.Error?.StartsWith("completion.store.notFound:", StringComparison.Ordinal) != true)
            return ApiResponse<FinalizationReceipt>.Fail(completionLoad.Error!,
                kind: completionLoad.ErrorKind, exception: completionLoad.Exception);
        if (!completionLoad.Success || completionLoad.Data is null)
            return ApiResponse<FinalizationReceipt>.Fail(
                $"evidence.finalize.completion.notFound: no persisted completion for run '{runId}'; the runner did not finish or did not save a record.",
                kind: ApiErrorKind.NotFound);
        // Defence in depth: the completion store's GetAsync already binds
        // identity, but re-check here so Finalize cannot build a receipt
        // against a completion payload whose embedded RunId drifted.
        if (!string.Equals(completionLoad.Data.RunId, runId, StringComparison.Ordinal))
            return ApiResponse<FinalizationReceipt>.Fail(
                ResearchIdentity.IdentityMismatchError("completion", runId),
                kind: ApiErrorKind.NotFound);

        // Preserve the run's terminal state in the committed manifest.
        ResearchRunCompletion authoritative = completionLoad.Data with { FinalState = run.State };

        ApiResponse writeResult = await writer.FinalizeAsync(bundleRoot, authoritative, cancellationToken).ConfigureAwait(false);
        if (!writeResult.Success)
            return ApiResponse<FinalizationReceipt>.Fail(writeResult.Error!, kind: writeResult.ErrorKind);

        // Count artifacts committed and hash the manifest.sha256 for the receipt.
        int artifactCount = 0;
        foreach (AdapterRunRecord r in authoritative.AdapterRecords)
        {
            string adapterDir = Path.Combine(bundleRoot, "artifacts", r.AdapterId);
            if (!Directory.Exists(adapterDir)) continue;
            foreach (string _ in Directory.EnumerateFiles(adapterDir, "*", SearchOption.AllDirectories)) artifactCount++;
        }

        string manifestHash;
        await using (FileStream fs = new(manifestSha256Path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            byte[] bytes = await SHA256.HashDataAsync(fs, cancellationToken).ConfigureAwait(false);
            manifestHash = Convert.ToHexString(bytes).ToLowerInvariant();
        }

        return ApiResponse<FinalizationReceipt>.Ok(new FinalizationReceipt(
            RunId: runId,
            FinalState: run.State,
            ManifestSha256: manifestHash,
            ArtifactCount: artifactCount,
            WrittenAtUtc: DateTime.UtcNow));
    }

    /// <inheritdoc />
    public Task<ApiResponse<BundleVerificationResult>> VerifyAsync(string runId, CancellationToken cancellationToken = default)
    {
        ApiResponse<ResolvedResearchPath> resolved = ResearchIdentity.ResolveRun(settings, runId);
        if (!resolved.Success || resolved.Data is null)
            return Task.FromResult(ApiResponse<BundleVerificationResult>.Fail(
                resolved.Error!, kind: resolved.ErrorKind, exception: resolved.Exception));

        string bundleRoot = resolved.Data.OwnedFolder;
        if (InspectBundleRoot(bundleRoot) is { } pathError)
            return Task.FromResult(ApiResponse<BundleVerificationResult>.Fail(
                pathError.Error!, kind: pathError.ErrorKind, exception: pathError.Exception));

        return verifier.VerifyAsync(bundleRoot, cancellationToken);
    }

    private ApiResponse? InspectBundleRoot(string bundleRoot)
    {
        try
        {
            if (ResearchPathProbe.Inspect(pathProbe, bundleRoot) is FileAttributes attributes &&
                (attributes & FileAttributes.Directory) != 0)
                return null;
            return ApiResponse.Fail("evidence.bundle.notFound: no evidence directory exists for the selected run.",
                kind: ApiErrorKind.NotFound);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ApiResponse.Fail("evidence.bundle.accessDenied: could not safely open the selected evidence directory.",
                kind: ApiErrorKind.AccessDenied, exception: ex);
        }
    }
}
