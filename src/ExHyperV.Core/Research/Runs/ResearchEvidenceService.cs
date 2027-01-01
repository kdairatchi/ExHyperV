using System;
using System.IO;
using System.Linq;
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
    private readonly TimeSpan transactionTimeout;

    /// <summary>Wires the evidence service to its persistence, writer, verifier, and settings.</summary>
    public ResearchEvidenceService(
        IResearchRunService runs,
        IResearchCompletionStore completions,
        IResearchEvidenceBundleWriter writer,
        IResearchEvidenceVerifier verifier,
        ResearchSettings settings)
        : this(runs, completions, writer, verifier, settings, ResearchPathProbe.Instance, ResearchRunTransaction.DefaultTimeout) { }

    internal ResearchEvidenceService(
        IResearchRunService runs,
        IResearchCompletionStore completions,
        IResearchEvidenceBundleWriter writer,
        IResearchEvidenceVerifier verifier,
        ResearchSettings settings,
        IResearchPathProbe pathProbe)
        : this(runs, completions, writer, verifier, settings, pathProbe, ResearchRunTransaction.DefaultTimeout) { }

    internal ResearchEvidenceService(
        IResearchRunService runs,
        IResearchCompletionStore completions,
        IResearchEvidenceBundleWriter writer,
        IResearchEvidenceVerifier verifier,
        ResearchSettings settings,
        IResearchPathProbe pathProbe,
        TimeSpan transactionTimeout)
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
        this.transactionTimeout = transactionTimeout;
    }

    /// <inheritdoc />
    public async Task<ApiResponse<FinalizationReceipt>> FinalizeAsync(string runId, CancellationToken cancellationToken = default)
    {
        ApiResponse<ResolvedResearchPath> resolvedId = ResearchIdentity.ResolveRun(settings, runId);
        if (!resolvedId.Success || resolvedId.Data is null)
            return ApiResponse<FinalizationReceipt>.Fail(resolvedId.Error!, kind: resolvedId.ErrorKind, exception: resolvedId.Exception);
        runId = resolvedId.Data.CanonicalId;

        using ResearchRunTransaction? transaction = await ResearchRunTransaction.AcquireAsync(
            resolvedId.Data.OwnedFolder, transactionTimeout, cancellationToken).ConfigureAwait(false);
        if (transaction is null)
            return ApiResponse<FinalizationReceipt>.Fail("evidence.finalize.timeout: another operation on the run is still active.",
                kind: ApiErrorKind.OperationFailed)
                .WithDiagnostic(CoreErrorCode.OperationTimedOut);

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
        var inventory = new SafeBundleInventory(bundleRoot, cancellationToken, pathProbe);
        bool alreadyCommitted;
        try { alreadyCommitted = inventory.IsFile(manifestSha256Path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return UnsafeBundle(ex);
        }
        if (alreadyCommitted)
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
        try
        {
            var files = inventory.ReadFiles();
            int artifactCount = 0;
            foreach (AdapterRunRecord record in authoritative.AdapterRecords)
            {
                string adapterPrefix = SafeBundleInventory.AdapterPrefix(bundleRoot, record.AdapterId);
                artifactCount += files.Count(path => SafeBundleInventory.IsUnder(path, adapterPrefix));
            }

            inventory.RequireFile(manifestSha256Path);
            await using FileStream fs = new(manifestSha256Path, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] bytes = await SHA256.HashDataAsync(fs, cancellationToken).ConfigureAwait(false);
            return ApiResponse<FinalizationReceipt>.Ok(new FinalizationReceipt(
                RunId: runId,
                FinalState: run.State,
                ManifestSha256: Convert.ToHexString(bytes).ToLowerInvariant(),
                ArtifactCount: artifactCount,
                WrittenAtUtc: DateTime.UtcNow));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return UnsafeBundle(ex);
        }
    }

    private static ApiResponse<FinalizationReceipt> UnsafeBundle(Exception ex) =>
        ApiResponse<FinalizationReceipt>.Fail(
            ReparsePointSafety.IsReparseRejection(ex)
                ? $"{SafeBundleInventory.UnsafeLinkCode}: could not safely inspect the evidence bundle."
                : "evidence.bundle.accessDenied: could not safely inspect the evidence bundle.",
            kind: ApiErrorKind.AccessDenied, exception: ex);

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
