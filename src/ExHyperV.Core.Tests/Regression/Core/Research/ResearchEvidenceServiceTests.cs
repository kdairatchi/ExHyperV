using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core.Research;

/// <summary>
/// Tests the external seam of <c>IResearchEvidenceService</c> — the only
/// interface MCP tools or a UI should consume. Caller-supplied bundle paths
/// and caller-supplied completion records are not part of this seam.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ResearchEvidenceServiceTests
{
    private string workspaceRoot = string.Empty;
    private ResearchSettings settings = ResearchSettings.Default;
    private ResearchRunService runSvc = default!;
    private ResearchCompletionStore completionStore = default!;
    private ResearchEvidenceService service = default!;

    [TestInitialize]
    public void Setup()
    {
        workspaceRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-EvidenceSvc", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspaceRoot);
        settings = ResearchSettings.Default with
        {
            Paths = PathConfig.Default with
            {
                Workspaces = Path.Combine(workspaceRoot, "labs"),
                Evidence = Path.Combine(workspaceRoot, "evidence"),
            },
        };
        runSvc = new ResearchRunService(settings);
        completionStore = new ResearchCompletionStore(settings);
        service = new ResearchEvidenceService(
            runSvc, completionStore,
            new ResearchEvidenceBundleWriter(),
            new ResearchEvidenceVerifier(),
            settings);
    }

    [TestCleanup]
    public void Teardown()
    {
        try { Directory.Delete(workspaceRoot, recursive: true); } catch { /* best-effort */ }
    }

    [TestMethod]
    public async Task Finalize_WhenAlreadyCommitted_RefusesWithoutOverwriting_ProtectsCommittedManifest()
    {
        Run planned = (await runSvc.PlanAsync(FixtureProfile(), labId: "lab-x")).Data!;
        _ = await runSvc.StartAsync(planned.RunId);
        _ = await runSvc.CompleteAsync(planned.RunId);
        _ = await completionStore.SaveAsync(planned.RunId,
            new ResearchRunCompletion(planned.RunId, RunState.Completed, []));

        string bundleRoot = Path.Combine(settings.Paths.Evidence, planned.RunId);
        Directory.CreateDirectory(bundleRoot);
        string manifestPath = Path.Combine(bundleRoot, ResearchEvidenceBundleWriter.ManifestSha256FileName);
        byte[] originalBytes = [0x73, 0x65, 0x6E, 0x74, 0x69, 0x6E, 0x65, 0x6C];
        File.WriteAllBytes(manifestPath, originalBytes);
        string originalSha = Convert.ToHexString(SHA256.HashData(originalBytes)).ToLowerInvariant();

        ApiResponse<FinalizationReceipt> second = await service.FinalizeAsync(planned.RunId, CancellationToken.None);

        Assert.IsFalse(second.Success, "Second finalize must refuse — bundles are immutable once committed.");
        Assert.AreEqual(ApiErrorKind.Conflict, second.ErrorKind);
        StringAssert.Contains(second.Error!, "evidence.finalize.alreadyFinalized");
        byte[] afterBytes = File.ReadAllBytes(manifestPath);
        string afterSha = Convert.ToHexString(SHA256.HashData(afterBytes)).ToLowerInvariant();
        Assert.AreEqual(originalSha, afterSha,
            "The committed manifest must be byte-identical after a refused re-finalize.");
    }

    [TestMethod]
    public async Task Finalize_WithNoPersistedCompletion_IsRefused()
    {
        Run planned = (await runSvc.PlanAsync(FixtureProfile(), labId: "lab-x")).Data!;
        _ = await runSvc.StartAsync(planned.RunId);
        _ = await runSvc.CompleteAsync(planned.RunId);
        Directory.CreateDirectory(Path.Combine(settings.Paths.Evidence, planned.RunId));

        ApiResponse<FinalizationReceipt> result = await service.FinalizeAsync(planned.RunId, CancellationToken.None);

        Assert.IsFalse(result.Success, "Finalize must refuse when no authoritative completion is persisted.");
        Assert.AreEqual(ApiErrorKind.NotFound, result.ErrorKind);
        StringAssert.Contains(result.Error!, "evidence.finalize.completion.notFound");
    }

    [TestMethod]
    public async Task Finalize_WithPersistedCompletion_CommitsManifest_AndReturnsReceipt_PreservingFinalState()
    {
        Run planned = (await runSvc.PlanAsync(FixtureProfile(), labId: "lab-x")).Data!;
        _ = await runSvc.StartAsync(planned.RunId);
        _ = await runSvc.CompleteAsync(planned.RunId);
        string bundleRoot = Path.Combine(settings.Paths.Evidence, planned.RunId);
        Directory.CreateDirectory(bundleRoot);

        // Simulate a prior adapter run: write an artifact and persist the completion that references it.
        string adapterDir = Path.Combine(bundleRoot, "artifacts", "hash-metadata");
        Directory.CreateDirectory(adapterDir);
        File.WriteAllText(Path.Combine(adapterDir, "result.json"), "{\"sha256\":\"abc\"}");
        ResearchRunCompletion completion = new(
            RunId: planned.RunId,
            FinalState: RunState.Completed,
            AdapterRecords:
            [
                new AdapterRunRecord(
                    AdapterId: "hash-metadata",
                    Metadata: new ToolMetadata("hash-metadata", "Hash Metadata", "0.1.0", "host", null, null, []),
                    PhaseRecords:
                    [
                        new AdapterPhaseRecord("run", "hash", true, null, null, null),
                    ]),
            ]);
        _ = await completionStore.SaveAsync(planned.RunId, completion);

        ApiResponse<FinalizationReceipt> result = await service.FinalizeAsync(planned.RunId, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(planned.RunId, result.Data!.RunId);
        Assert.AreEqual(RunState.Completed, result.Data.FinalState);
        Assert.AreEqual(1, result.Data.ArtifactCount);
        Assert.AreEqual(64, result.Data.ManifestSha256.Length,
            "Receipt's manifest hash must be a 64-char hex SHA-256.");
        Assert.IsTrue(File.Exists(Path.Combine(bundleRoot, ResearchEvidenceBundleWriter.ManifestSha256FileName)));
    }

    [TestMethod]
    [DataRow(RunState.Errored)]
    [DataRow(RunState.Cancelled)]
    public async Task Finalize_PreservesTerminalFailureStatesInCommittedManifest(RunState terminal)
    {
        Run planned = (await runSvc.PlanAsync(FixtureProfile(), labId: "lab-x")).Data!;
        _ = await runSvc.StartAsync(planned.RunId);
        if (terminal == RunState.Errored)
            _ = await runSvc.ErrorAsync(planned.RunId, "adapter.failed", "simulated failure");
        else
            _ = await runSvc.CancelAsync(planned.RunId, "researcher aborted");

        string bundleRoot = Path.Combine(settings.Paths.Evidence, planned.RunId);
        Directory.CreateDirectory(bundleRoot);
        _ = await completionStore.SaveAsync(planned.RunId,
            new ResearchRunCompletion(planned.RunId,
                // Store captured the state it saw when the runner stopped (Running).
                // The service must override with the run's actual terminal state
                // so the committed manifest preserves Errored or Cancelled, never
                // claims a false Completed.
                FinalState: RunState.Running,
                AdapterRecords: []));

        ApiResponse<FinalizationReceipt> result = await service.FinalizeAsync(planned.RunId, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(terminal, result.Data!.FinalState,
            "Receipt must reflect the run's actual terminal state, not stale completion data.");
    }

    [TestMethod]
    public async Task Finalize_WhileRunStillRunning_IsRefused_BeforeWriterIsInvoked()
    {
        // Plan a run, Start it (transitions to Running), do NOT complete.
        Run planned = (await runSvc.PlanAsync(FixtureProfile(), labId: "lab-x")).Data!;
        _ = await runSvc.StartAsync(planned.RunId);

        ApiResponse<FinalizationReceipt> result = await service.FinalizeAsync(planned.RunId, CancellationToken.None);

        Assert.IsFalse(result.Success, "Finalize must refuse while the run is still Running.");
        Assert.AreEqual(ApiErrorKind.InvalidState, result.ErrorKind);
        StringAssert.Contains(result.Error!, "evidence.finalize.runStillRunning");

        string bundleRoot = Path.Combine(settings.Paths.Evidence, planned.RunId);
        string manifest = Path.Combine(bundleRoot, ResearchEvidenceBundleWriter.ManifestSha256FileName);
        Assert.IsFalse(File.Exists(manifest),
            "No commit marker may exist when finalize refused — the writer must not have been invoked.");
    }

    [TestMethod]
    public async Task FinalizationAndCompletionSaveShareRunTransaction()
    {
        Run planned = (await runSvc.PlanAsync(FixtureProfile(), "lab-x")).Data!;
        Assert.IsTrue((await runSvc.StartAsync(planned.RunId)).Success);
        Assert.IsTrue((await runSvc.CompleteAsync(planned.RunId)).Success);
        Assert.IsTrue((await completionStore.SaveAsync(planned.RunId, new(planned.RunId, RunState.Completed, []))).Success);
        string bundle = Path.Combine(settings.Paths.Evidence, planned.RunId);
        string orphan = Path.Combine(bundle, ".completion.json.older-attempt.writing");
        await File.WriteAllTextAsync(orphan, "{");
        var writer = new PausedWriter();
        var pausedService = new ResearchEvidenceService(runSvc, completionStore, writer, new ResearchEvidenceVerifier(), settings);
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var finalizing = pausedService.FinalizeAsync(planned.RunId, budget.Token);
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
        try
        {
            await writer.Entered.Task.WaitAsync(budget.Token);
            var save = completionStore.SaveAsync(planned.RunId, new(planned.RunId, RunState.Errored, []), waiting.Token);
            waiting.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() => save);
        }
        finally
        {
            writer.Release.TrySetResult();
            await finalizing;
        }

        Assert.IsTrue(finalizing.Result.Success, finalizing.Result.Error);
        Assert.IsFalse(File.Exists(orphan));
        Assert.IsTrue((await service.VerifyAsync(planned.RunId)).Data!.ChecksumVerified);
        Assert.AreEqual(RunState.Completed, (await completionStore.GetAsync(planned.RunId)).Data!.FinalState);
    }

    // R-08 ORACLE follow-up (2026-12-31): the evidence-finalization
    // commit-marker and receipt-calculation boundary are two distinct
    // surfaces. These tests pin them separately from run-manifest
    // publication so the caller can distinguish "committed" from
    // "never committed" at the FAIL return — not only by a second call.

    [TestMethod]
    public async Task Finalize_CommitMarker_IsAbsentBeforeAndPresentAfterSuccess()
    {
        Run planned = (await runSvc.PlanAsync(FixtureProfile(), "lab-x")).Data!;
        _ = await runSvc.StartAsync(planned.RunId);
        _ = await runSvc.CompleteAsync(planned.RunId);
        string bundleRoot = Path.Combine(settings.Paths.Evidence, planned.RunId);
        Directory.CreateDirectory(bundleRoot);
        _ = await completionStore.SaveAsync(planned.RunId,
            new ResearchRunCompletion(planned.RunId, RunState.Completed, []));
        string commitMarker = Path.Combine(bundleRoot, ResearchEvidenceBundleWriter.ManifestSha256FileName);

        Assert.IsFalse(File.Exists(commitMarker),
            "Pre-condition: no commit marker before finalize.");

        ApiResponse<FinalizationReceipt> result = await service.FinalizeAsync(planned.RunId, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.IsTrue(File.Exists(commitMarker),
            "Commit marker (manifest.sha256) is the single on-disk signal that the bundle is committed.");
    }

    [TestMethod]
    public async Task Finalize_ReceiptManifestSha256_EqualsOnDiskCommitMarkerHash()
    {
        // Receipt-calculation boundary: the receipt's ManifestSha256 is a
        // SHA-256 over the committed on-disk marker file, not over its
        // in-memory computation. Callers that re-verify the receipt must
        // be able to hash the file back and get the same value.
        Run planned = (await runSvc.PlanAsync(FixtureProfile(), "lab-x")).Data!;
        _ = await runSvc.StartAsync(planned.RunId);
        _ = await runSvc.CompleteAsync(planned.RunId);
        string bundleRoot = Path.Combine(settings.Paths.Evidence, planned.RunId);
        Directory.CreateDirectory(bundleRoot);
        _ = await completionStore.SaveAsync(planned.RunId,
            new ResearchRunCompletion(planned.RunId, RunState.Completed, []));

        ApiResponse<FinalizationReceipt> result = await service.FinalizeAsync(planned.RunId, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        string commitMarker = Path.Combine(bundleRoot, ResearchEvidenceBundleWriter.ManifestSha256FileName);
        byte[] fileBytes = await File.ReadAllBytesAsync(commitMarker);
        string recomputedHash = Convert.ToHexString(SHA256.HashData(fileBytes)).ToLowerInvariant();
        Assert.AreEqual(recomputedHash, result.Data!.ManifestSha256,
            "The receipt must expose a hash the caller can re-verify from the committed on-disk bytes.");
    }

    [TestMethod]
    public async Task Finalize_WriterReturnsFail_CommitMarkerAbsent_SecondCallCanRetry()
    {
        // Pre-commit failure boundary: when the writer returns Fail
        // (before its File.Move of manifest.sha256), the service
        // forwards the error, no commit marker lands on disk, and
        // a retry-grade caller can call FinalizeAsync again without
        // seeing evidence.finalize.alreadyFinalized.
        Run planned = (await runSvc.PlanAsync(FixtureProfile(), "lab-x")).Data!;
        _ = await runSvc.StartAsync(planned.RunId);
        _ = await runSvc.CompleteAsync(planned.RunId);
        string bundleRoot = Path.Combine(settings.Paths.Evidence, planned.RunId);
        Directory.CreateDirectory(bundleRoot);
        _ = await completionStore.SaveAsync(planned.RunId,
            new ResearchRunCompletion(planned.RunId, RunState.Completed, []));

        var failing = new FailingWriter("bundle.writer.finalize.failed: simulated failure");
        var failingService = new ResearchEvidenceService(
            runSvc, completionStore, failing, new ResearchEvidenceVerifier(), settings);

        ApiResponse<FinalizationReceipt> first = await failingService.FinalizeAsync(planned.RunId, CancellationToken.None);
        Assert.IsFalse(first.Success);
        StringAssert.Contains(first.Error!, "bundle.writer.finalize.failed");
        string commitMarker = Path.Combine(bundleRoot, ResearchEvidenceBundleWriter.ManifestSha256FileName);
        Assert.IsFalse(File.Exists(commitMarker),
            "Writer failure before its commit must leave no commit marker — the receipt-calc boundary is unreachable.");

        // The retry on the real service must succeed — the earlier
        // failure did NOT commit, so the second call is not refused
        // with alreadyFinalized.
        ApiResponse<FinalizationReceipt> retry = await service.FinalizeAsync(planned.RunId, CancellationToken.None);
        Assert.IsTrue(retry.Success, retry.Error);
        Assert.IsTrue(File.Exists(commitMarker));
    }

    /// <summary>
    /// ORACLE 2026-12-31 R-08 bounded verification: the earlier test with
    /// this name asserted the commit-marker's presence but did NOT exercise
    /// a real post-commit failure — the writer succeeded and the receipt
    /// calc also succeeded, so the "ReceiptCalcFailure" claim was vacuous.
    /// This test exercises an actual post-commit failure: the real writer
    /// commits manifest.sha256 via its File.Move, then an exclusive
    /// (FileShare.None) handle is held open on that marker so the
    /// service's subsequent SHA-256 read fails with ERROR_SHARING_VIOLATION.
    /// The commit-marker IS on disk; the receipt step cannot complete.
    /// </summary>
    [TestMethod]
    public async Task Finalize_PostCommitReceiptFailure_LeavesCommitMarker_AndRecoversThroughVerify()
    {
        Run planned = (await runSvc.PlanAsync(FixtureProfile(), "lab-x")).Data!;
        _ = await runSvc.StartAsync(planned.RunId);
        _ = await runSvc.CompleteAsync(planned.RunId);
        string bundleRoot = Path.Combine(settings.Paths.Evidence, planned.RunId);
        Directory.CreateDirectory(bundleRoot);
        _ = await completionStore.SaveAsync(planned.RunId,
            new ResearchRunCompletion(planned.RunId, RunState.Completed, []));

        using var lockingWriter = new CommitAndLockWriter();
        var sabotagedService = new ResearchEvidenceService(
            runSvc, completionStore, lockingWriter, new ResearchEvidenceVerifier(), settings);

        ApiResponse<FinalizationReceipt> first = await sabotagedService.FinalizeAsync(planned.RunId, CancellationToken.None);
        string commitMarker = Path.Combine(bundleRoot, ResearchEvidenceBundleWriter.ManifestSha256FileName);

        Assert.IsFalse(first.Success,
            "Post-commit receipt-calc failure must surface as a Fail envelope — the caller observing success would assume the receipt was produced.");
        Assert.AreEqual(ApiErrorKind.AccessDenied, first.ErrorKind,
            "Shared-violation during the SHA-256 read is classified as AccessDenied, not Conflict.");
        Assert.IsTrue(File.Exists(commitMarker),
            "After a POST-commit failure, the commit marker is on disk — the bundle is observably committed.");

        // Release the lock so the recovery steps can actually read the
        // marker file.
        lockingWriter.Release();

        // Recovery via research_evidence_verify (the external MCP tool
        // calls through ResearchEvidenceService.VerifyAsync). The bundle
        // committed by the writer must verify cleanly: every artifact
        // referenced in manifest.sha256 is on disk and still hashes.
        ApiResponse<BundleVerificationResult> verify = await service.VerifyAsync(planned.RunId);
        Assert.IsTrue(verify.Success, verify.Error);
        Assert.IsTrue(verify.Data!.ChecksumVerified,
            "A bundle that committed its manifest.sha256 must verify — the receipt-calc failure never touched the integrity bytes.");

        // Observable "committed" signal: a second FinalizeAsync must refuse
        // with alreadyFinalized / Conflict, which is how callers distinguish
        // "committed but no receipt" from "never committed" at retry time.
        ApiResponse<FinalizationReceipt> second = await service.FinalizeAsync(planned.RunId, CancellationToken.None);
        Assert.IsFalse(second.Success);
        Assert.AreEqual(ApiErrorKind.Conflict, second.ErrorKind);
        StringAssert.Contains(second.Error!, "evidence.finalize.alreadyFinalized");
    }

    [TestMethod]
    public async Task Finalize_PreCommitCancellation_CommitMarkerNeverAppears()
    {
        // Cancellation-before-commit boundary: a cancelled finalize
        // whose writer cancelled mid-serialize must leave the bundle
        // uncommitted — same observable state as never-committed.
        Run planned = (await runSvc.PlanAsync(FixtureProfile(), "lab-x")).Data!;
        _ = await runSvc.StartAsync(planned.RunId);
        _ = await runSvc.CompleteAsync(planned.RunId);
        string bundleRoot = Path.Combine(settings.Paths.Evidence, planned.RunId);
        Directory.CreateDirectory(bundleRoot);
        _ = await completionStore.SaveAsync(planned.RunId,
            new ResearchRunCompletion(planned.RunId, RunState.Completed, []));

        using var pausedCts = new CancellationTokenSource();
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var writer = new PausedWriter();
        var pausedService = new ResearchEvidenceService(
            runSvc, completionStore, writer, new ResearchEvidenceVerifier(), settings);

        Task<ApiResponse<FinalizationReceipt>> finalizing = pausedService.FinalizeAsync(planned.RunId, pausedCts.Token);
        try
        {
            await writer.Entered.Task.WaitAsync(budget.Token);
            pausedCts.Cancel();  // Cancel before PausedWriter forwards to the real writer.
            writer.Release.TrySetResult();
            await Assert.ThrowsAsync<OperationCanceledException>(() => finalizing);
        }
        catch
        {
            writer.Release.TrySetResult();
            throw;
        }

        string commitMarker = Path.Combine(bundleRoot, ResearchEvidenceBundleWriter.ManifestSha256FileName);
        Assert.IsFalse(File.Exists(commitMarker),
            "Pre-commit cancellation must not leave a commit marker — the bundle is observably not committed.");
    }

    private sealed class PausedWriter : IResearchEvidenceBundleWriter
    {
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ApiResponse> FinalizeAsync(string bundleRoot, ResearchRunCompletion completion, CancellationToken cancellationToken)
        {
            Entered.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return await new ResearchEvidenceBundleWriter().FinalizeAsync(bundleRoot, completion, cancellationToken);
        }
    }

    private sealed class FailingWriter(string reason) : IResearchEvidenceBundleWriter
    {
        public Task<ApiResponse> FinalizeAsync(string bundleRoot, ResearchRunCompletion completion, CancellationToken cancellationToken)
            => Task.FromResult(ApiResponse.Fail(reason, kind: ApiErrorKind.OperationFailed));
    }

    private sealed class CommitOnlyWriter : IResearchEvidenceBundleWriter
    {
        public Task<ApiResponse> FinalizeAsync(string bundleRoot, ResearchRunCompletion completion, CancellationToken cancellationToken)
            => new ResearchEvidenceBundleWriter().FinalizeAsync(bundleRoot, completion, cancellationToken);
    }

    /// <summary>
    /// Delegates to the real writer (so manifest.sha256 commits), then
    /// holds an exclusive FileShare.None handle on the committed marker
    /// before returning. This forces the caller's subsequent SHA-256
    /// open — <c>FileAccess.Read, FileShare.Read</c> — to fail with
    /// ERROR_SHARING_VIOLATION, exercising the genuine post-commit
    /// receipt-calc failure boundary.
    /// </summary>
    private sealed class CommitAndLockWriter : IResearchEvidenceBundleWriter, IDisposable
    {
        private FileStream? lockStream;

        public async Task<ApiResponse> FinalizeAsync(string bundleRoot, ResearchRunCompletion completion, CancellationToken cancellationToken)
        {
            ApiResponse result = await new ResearchEvidenceBundleWriter()
                .FinalizeAsync(bundleRoot, completion, cancellationToken).ConfigureAwait(false);
            if (!result.Success) return result;

            string manifestSha256Path = Path.Combine(bundleRoot,
                ResearchEvidenceBundleWriter.ManifestSha256FileName);
            lockStream = new FileStream(manifestSha256Path, FileMode.Open,
                FileAccess.Read, FileShare.None);
            return result;
        }

        public void Release() { lockStream?.Dispose(); lockStream = null; }
        public void Dispose() => Release();
    }

    private static ResolvedProfile FixtureProfile()
    {
        Profile p = new()
        {
            SchemaVersion = "0.1.0",
            Id = "svc-fixture",
            Revision = 1,
            Name = "Service Fixture",
            OsFamily = "windows",
            Isolation = new ProfileIsolation { Mode = "offline", ScopeRequired = false },
            BaseImage = new ProfileBaseImage { Id = "img", Version = "1.0.0", Sha256 = new string('0', 64) },
            Resources = new ProfileResources { Vcpu = 2, MemoryMiB = 4096, DiskGiB = 40 },
            Integration = new ProfileIntegration { Clipboard = false, Usb = false, HostMounts = [], Passthrough = [], EnhancedSession = false },
            Confirmations = [],
            Tools = [new ProfileTool { Adapter = "hash-metadata", Version = "0.1.0", Side = "host" }],
            Steps = [new ProfileStep { Id = "hash", Type = "run", Adapter = "hash-metadata" }],
            Evidence = new ProfileEvidence { RetentionDays = 30 },
        };
        return new ResolvedProfile(p, Sha256: new string('a', 64), ExtendsChain: [p.Id]);
    }
}
