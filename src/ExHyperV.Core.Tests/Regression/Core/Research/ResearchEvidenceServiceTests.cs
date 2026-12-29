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
