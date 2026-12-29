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
/// End-to-end integration: real ResearchRunService + real ProfileLoader-driven
/// ResolvedProfile + real HashMetadataAdapter + real ResearchAdapterRunner
/// against a controlled temporary evidence directory. No Hyper-V, no mocks
/// at the service or adapter layer — this is the qualification gate for
/// T10c's "execute cannot bypass confirmations" and "duplicate / concurrent
/// execution are refused before adapters run" invariants.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ResearchRunEndToEndTests
{
    private string workspaceRoot = string.Empty;
    private string targetFile = string.Empty;
    private ResearchSettings settings = ResearchSettings.Default;

    [TestInitialize]
    public void Setup()
    {
        workspaceRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-RunEndToEnd", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspaceRoot);
        settings = ResearchSettings.Default with
        {
            Paths = PathConfig.Default with
            {
                Workspaces = Path.Combine(workspaceRoot, "labs"),
                Evidence = Path.Combine(workspaceRoot, "evidence"),
            },
        };
        targetFile = Path.Combine(workspaceRoot, "subject.bin");
        File.WriteAllBytes(targetFile, [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00]);
    }

    [TestCleanup]
    public void Teardown()
    {
        try { Directory.Delete(workspaceRoot, recursive: true); } catch { /* best-effort */ }
    }

    [TestMethod]
    public async Task Execute_WithoutConfirmation_IsRejectedByStartGate_BeforeAdaptersRun()
    {
        ResolvedProfile profile = BuildProfile(confirmations: ["destroy"]);
        ResearchRunService runSvc = new(settings);
        var hashAdapter = new HashMetadataAdapter();
        ToolAdapterRegistry registry = new([hashAdapter]);
        ResearchAdapterRunner runner = new(runSvc, registry);

        Run planned = (await runSvc.PlanAsync(profile, labId: "lab-x")).Data!;
        // No AddConfirmationAsync call. research_run_execute must refuse via Core StartAsync.

        ApiResponse<ResearchRunCompletion> result = await runner.ExecuteAsync(
            planned.RunId, profile,
            new AdapterInput(targetFile, new Dictionary<string, string>()),
            bundleRoot: GetEvidenceRoot(planned.RunId),
            CancellationToken.None);

        Assert.IsFalse(result.Success, "Execute without confirmation must fail — the confirmation gate cannot be bypassed via the execute path.");
        StringAssert.Contains(result.Error!, "missingConfirmations");

        Run after = (await runSvc.GetAsync(planned.RunId)).Data!;
        Assert.AreEqual(RunState.Planned, after.State,
            "Run must remain Planned when StartAsync refuses; no state advance, no adapter work.");
    }

    [TestMethod]
    public async Task Execute_WithConfirmation_RealAdapter_ProducesHashArtifactAndCompletesRun()
    {
        ResolvedProfile profile = BuildProfile(confirmations: ["destroy"]);
        ResearchRunService runSvc = new(settings);
        var hashAdapter = new HashMetadataAdapter();
        ToolAdapterRegistry registry = new([hashAdapter]);
        ResearchAdapterRunner runner = new(runSvc, registry);

        Run planned = (await runSvc.PlanAsync(profile, labId: "lab-x")).Data!;
        _ = await runSvc.AddConfirmationAsync(planned.RunId, "destroy", acknowledgedBy: "tester");

        string bundleRoot = GetEvidenceRoot(planned.RunId);
        ApiResponse<ResearchRunCompletion> result = await runner.ExecuteAsync(
            planned.RunId, profile,
            new AdapterInput(targetFile, new Dictionary<string, string>()),
            bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(RunState.Completed, result.Data!.FinalState);

        Run after = (await runSvc.GetAsync(planned.RunId)).Data!;
        Assert.AreEqual(RunState.Completed, after.State);
        Assert.IsTrue(after.Steps.All(s => s.State == RunStepState.Succeeded), "Every step should have succeeded.");

        // Verify the hash-metadata adapter actually wrote its result into the bundle and
        // computed the real SHA-256 of our subject file.
        string? jsonPath = Directory.EnumerateFiles(bundleRoot, "*.json", SearchOption.AllDirectories)
            .FirstOrDefault(p => p.Contains("hash-metadata", StringComparison.Ordinal));
        Assert.IsNotNull(jsonPath, "hash-metadata adapter must have written a JSON artifact.");
        string content = await File.ReadAllTextAsync(jsonPath);
        string expectedSha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(targetFile))).ToLowerInvariant();
        StringAssert.Contains(content, expectedSha, "Artifact must contain the real SHA-256 of the subject file.");
    }

    [TestMethod]
    public async Task Execute_Concurrent_WithRealService_OnlyOneSucceeds()
    {
        // Two parallel executions of the same runId against the real service.
        // The runner's per-run SemaphoreSlim guarantees exactly one proceeds;
        // the other returns adapter.runner.exclusivity before adapters run.
        ResolvedProfile profile = BuildProfile(confirmations: [], adapterId: "noop");
        ResearchRunService runSvc = new(settings);
        var slow = new DelayAdapter("noop", TimeSpan.FromMilliseconds(1_500));
        ToolAdapterRegistry registry = new([slow]);
        ResearchAdapterRunner runner = new(runSvc, registry);

        Run planned = (await runSvc.PlanAsync(profile, labId: "lab-x")).Data!;
        string bundleRoot = GetEvidenceRoot(planned.RunId);
        AdapterInput input = new(targetFile, new Dictionary<string, string>());

        Task<ApiResponse<ResearchRunCompletion>> a =
            Task.Run(() => runner.ExecuteAsync(planned.RunId, profile, input, bundleRoot, CancellationToken.None));
        // Spin until the first call entered the adapter — up to 5 s.
        for (int i = 0; i < 500 && !slow.EnteredRun; i++) await Task.Delay(10);
        if (!slow.EnteredRun && a.IsFaulted)
            Assert.Fail($"Primary execution faulted before reaching the adapter: {a.Exception}");
        Assert.IsTrue(slow.EnteredRun,
            $"Primary execution never reached the adapter within the timeout (task status: {a.Status}).");

        ApiResponse<ResearchRunCompletion> b = await runner.ExecuteAsync(
            planned.RunId, profile, input, bundleRoot, CancellationToken.None);

        Assert.IsFalse(b.Success, "Second concurrent execute must be refused.");
        Assert.AreEqual(ApiErrorKind.Conflict, b.ErrorKind);
        StringAssert.Contains(b.Error!, "adapter.runner.exclusivity");

        ApiResponse<ResearchRunCompletion> first = await a;
        Assert.IsTrue(first.Success, first.Error);
    }

    [TestMethod]
    public async Task Execute_OnSuccess_PersistsCompletionForLaterFinalize()
    {
        ResolvedProfile profile = BuildProfile(confirmations: []);
        ResearchRunService runSvc = new(settings);
        ResearchCompletionStore completionStore = new(settings);
        ToolAdapterRegistry registry = new([new HashMetadataAdapter()]);
        ResearchAdapterRunner runner = new(runSvc, registry, completionStore);

        Run planned = (await runSvc.PlanAsync(profile, labId: "lab-x")).Data!;
        string bundleRoot = GetEvidenceRoot(planned.RunId);
        AdapterInput input = new(targetFile, new Dictionary<string, string>());

        ApiResponse<ResearchRunCompletion> result = await runner.ExecuteAsync(
            planned.RunId, profile, input, bundleRoot, CancellationToken.None);
        Assert.IsTrue(result.Success, result.Error);

        ApiResponse<ResearchRunCompletion> loaded = await completionStore.GetAsync(planned.RunId);
        Assert.IsTrue(loaded.Success, "Runner must persist the completion record so finalize has authoritative data.");
        Assert.AreEqual(result.Data!.RunId, loaded.Data!.RunId);
        Assert.AreEqual(result.Data.AdapterRecords.Count, loaded.Data.AdapterRecords.Count);
    }

    [TestMethod]
    public async Task Execute_AfterCompletion_IsRejectedAsTerminal()
    {
        ResolvedProfile profile = BuildProfile(confirmations: []);
        ResearchRunService runSvc = new(settings);
        var hashAdapter = new HashMetadataAdapter();
        ToolAdapterRegistry registry = new([hashAdapter]);
        ResearchAdapterRunner runner = new(runSvc, registry);

        Run planned = (await runSvc.PlanAsync(profile, labId: "lab-x")).Data!;
        string bundleRoot = GetEvidenceRoot(planned.RunId);
        AdapterInput input = new(targetFile, new Dictionary<string, string>());

        ApiResponse<ResearchRunCompletion> first = await runner.ExecuteAsync(planned.RunId, profile, input, bundleRoot, CancellationToken.None);
        Assert.IsTrue(first.Success, first.Error);

        ApiResponse<ResearchRunCompletion> second = await runner.ExecuteAsync(planned.RunId, profile, input, bundleRoot, CancellationToken.None);
        Assert.IsFalse(second.Success, "A completed run cannot be re-executed.");
        Assert.AreEqual(ApiErrorKind.InvalidState, second.ErrorKind);
        StringAssert.Contains(second.Error!, "adapter.runner.start.terminalState");
    }

    private string GetEvidenceRoot(string runId) => Path.Combine(settings.Paths.Evidence, runId);

    private static ResolvedProfile BuildProfile(IReadOnlyList<string> confirmations, string adapterId = "hash-metadata")
    {
        Profile p = new()
        {
            SchemaVersion = "0.1.0",
            Id = "e2e-fixture",
            Revision = 1,
            Name = "End-to-end Fixture",
            OsFamily = "windows",
            Isolation = new ProfileIsolation { Mode = "offline", ScopeRequired = false },
            BaseImage = new ProfileBaseImage { Id = "img", Version = "1.0.0", Sha256 = new string('0', 64) },
            Resources = new ProfileResources { Vcpu = 2, MemoryMiB = 4096, DiskGiB = 40 },
            Integration = new ProfileIntegration
            {
                Clipboard = false, Usb = false,
                HostMounts = [], Passthrough = [], EnhancedSession = false,
            },
            Confirmations = [.. confirmations],
            Tools = [new ProfileTool { Adapter = adapterId, Version = "0.1.0", Side = "host" }],
            Steps =
            [
                new ProfileStep { Id = "step1", Type = "run", Adapter = adapterId },
            ],
            Evidence = new ProfileEvidence { RetentionDays = 30 },
        };
        return new ResolvedProfile(p, Sha256: new string('a', 64), ExtendsChain: [p.Id]);
    }

    private sealed class DelayAdapter : IToolAdapter
    {
        private readonly TimeSpan delay;
        public DelayAdapter(string id, TimeSpan delay)
        {
            this.delay = delay;
            Metadata = new ToolMetadata(
                Id: id, DisplayName: id, Version: "1.0.0", Side: "host",
                License: null, Verification: null, Capabilities: []);
        }
        public ToolMetadata Metadata { get; }
        public bool EnteredRun { get; private set; }

        public Task<ApiResponse<AdapterPreflightResult>> PreflightAsync(AdapterInput input, CancellationToken cancellationToken)
            => Task.FromResult(ApiResponse<AdapterPreflightResult>.Ok(new AdapterPreflightResult(true, [])));

        public async Task<ApiResponse<AdapterOutput>> RunAsync(AdapterInput input, string runDir, CancellationToken cancellationToken)
        {
            EnteredRun = true;
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            return ApiResponse<AdapterOutput>.Ok(AdapterOutput.Empty);
        }

        public Task<ApiResponse<AdapterOutput>> CollectAsync(AdapterOutput runOutput, string runDir, CancellationToken cancellationToken)
            => Task.FromResult(ApiResponse<AdapterOutput>.Ok(runOutput));
        public Task<ApiResponse<AdapterOutput>> SanitizeAsync(AdapterOutput artifacts, string runDir, CancellationToken cancellationToken)
            => Task.FromResult(ApiResponse<AdapterOutput>.Ok(artifacts));
        public Task<ApiResponse> CleanupAsync(string runDir, CancellationToken cancellationToken)
            => Task.FromResult(ApiResponse.Ok());
    }
}
