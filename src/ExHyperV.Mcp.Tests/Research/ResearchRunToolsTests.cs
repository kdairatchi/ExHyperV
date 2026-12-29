using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Mcp.Hosting;
using ExHyperV.Mcp.Tools;
using ExHyperV.Research;
using ExHyperV.Tools;
using ModelContextProtocol.Protocol;

namespace ExHyperV.Mcp.Tests.Research;

/// <summary>
/// MCP-level coverage for the run surface. Discoverability + the
/// confirmation-bypass invariant: Execute cannot run a Planned run that is
/// missing its confirmations, even if the caller skips research_run_start.
/// </summary>
[TestClass]
public sealed class ResearchRunToolsTests
{
    [TestMethod]
    public void Research_Toolset_Exposes_All_Eight_Run_Tools()
    {
        string[] expected =
        [
            "research_run_plan",
            "research_run_ack_confirmation",
            "research_run_ack_warning",
            "research_run_start",
            "research_run_execute",
            "research_run_get",
            "research_run_list",
            "research_run_cancel",
        ];

        var options = McpLaunchOptions.Parse(["--toolsets", "research", "--access", "manage", "--loading", "all", "--profile", "full"]);
        var names = options.Definitions.Select(d => d.Name).ToHashSet(StringComparer.Ordinal);

        foreach (string tool in expected)
            Assert.IsTrue(names.Contains(tool), $"research toolset missing run tool: {tool}");
    }

    [TestMethod]
    public async Task Execute_WithoutConfirmation_FailsAtStartGate_NoBundleProduced()
    {
        // Full MCP stack: real ResearchRunService, real ProfileResolver (served
        // by an in-memory store), real adapter runner, counting adapter.
        string workspaceRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-RunToolsTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspaceRoot);
        try
        {
            ResearchSettings settings = ResearchSettings.Default with
            {
                Paths = PathConfig.Default with
                {
                    Workspaces = Path.Combine(workspaceRoot, "labs"),
                    Evidence = Path.Combine(workspaceRoot, "evidence"),
                },
            };
            string targetFile = Path.Combine(workspaceRoot, "subject.bin");
            File.WriteAllBytes(targetFile, [0x01, 0x02, 0x03]);

            InMemoryProfileStore store = new();
            store.Add("fixture", ProfileJsonRequiringConfirmation());
            ProfileResolver resolver = new(store);
            ResearchRunService runSvc = new(settings);
            var counter = new CountingAdapter("hash-metadata");
            ToolAdapterRegistry registry = new([counter]);
            ResearchAdapterRunner runner = new(runSvc, registry);
            ResearchRunTools tools = new(runSvc, runner, resolver, settings);

            // Plan a run — the profile declares confirmations ["destroy"].
            CallToolResult plan = await tools.Plan("fixture", "lab-x");
            Assert.IsFalse(plan.IsError == true, plan.StructuredContent?.GetRawText());
            string runId = plan.StructuredContent!.Value.GetProperty("runId").GetString()!;

            // Skip ack_confirmation entirely. Call Execute directly.
            CallToolResult execute = await tools.Execute(runId, targetFile);

            Assert.IsTrue(execute.IsError == true, "Execute must refuse when confirmations are missing.");
            string err = execute.StructuredContent!.Value.GetRawText();
            StringAssert.Contains(err, "missingConfirmations",
                "Core StartAsync's confirmation gate must surface through Execute.");
            Assert.AreEqual(0, counter.RunCalls,
                "No adapter method may run when StartAsync refuses — the confirmation gate is never bypassed.");

            // The run must still be Planned on disk — StartAsync's refusal cannot
            // have advanced state, and no step should have transitioned out of
            // the Pending placeholder PlanAsync wrote.
            Run after = (await runSvc.GetAsync(runId)).Data!;
            Assert.AreEqual(RunState.Planned, after.State);
            Assert.IsTrue(after.Steps.All(s => s.State == RunStepState.Pending),
                "No step may have advanced past Pending when StartAsync refused.");
        }
        finally
        {
            try { Directory.Delete(workspaceRoot, recursive: true); } catch { /* best-effort */ }
        }
    }

    [TestMethod]
    public async Task Execute_WithConfirmation_RunsToCompletion_UnderBundleRootForThisRun()
    {
        string workspaceRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-RunToolsTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspaceRoot);
        try
        {
            ResearchSettings settings = ResearchSettings.Default with
            {
                Paths = PathConfig.Default with
                {
                    Workspaces = Path.Combine(workspaceRoot, "labs"),
                    Evidence = Path.Combine(workspaceRoot, "evidence"),
                },
            };
            string targetFile = Path.Combine(workspaceRoot, "subject.bin");
            File.WriteAllBytes(targetFile, [0xAA, 0xBB, 0xCC]);

            InMemoryProfileStore store = new();
            store.Add("fixture", ProfileJsonRequiringConfirmation());
            ProfileResolver resolver = new(store);
            ResearchRunService runSvc = new(settings);
            ToolAdapterRegistry registry = new([new HashMetadataAdapter()]);
            ResearchAdapterRunner runner = new(runSvc, registry);
            ResearchRunTools tools = new(runSvc, runner, resolver, settings);

            CallToolResult plan = await tools.Plan("fixture", "lab-x");
            string runId = plan.StructuredContent!.Value.GetProperty("runId").GetString()!;
            _ = await tools.AckConfirmation(runId, "destroy", "tester");

            CallToolResult execute = await tools.Execute(runId, targetFile);
            Assert.IsFalse(execute.IsError == true, execute.StructuredContent?.GetRawText());

            // Evidence must have landed under Paths.Evidence/<runId>/, not somewhere else.
            string bundleRoot = Path.Combine(settings.Paths.Evidence, runId);
            Assert.IsTrue(Directory.Exists(bundleRoot), "Bundle root must live under the configured evidence path.");
            string[] artifacts = Directory.GetFiles(bundleRoot, "*.json", SearchOption.AllDirectories);
            Assert.IsTrue(artifacts.Length > 0, "Hash adapter must have written at least one artifact.");
            foreach (string p in artifacts)
                StringAssert.StartsWith(p, bundleRoot,
                    "Every artifact path must be confined to the intended run's bundle root.");
        }
        finally
        {
            try { Directory.Delete(workspaceRoot, recursive: true); } catch { /* best-effort */ }
        }
    }

    private static string ProfileJsonRequiringConfirmation() => """
        {
          "schemaVersion": "0.1.0",
          "id": "fixture",
          "revision": 1,
          "name": "Fixture",
          "osFamily": "windows",
          "isolation": { "mode": "offline", "scopeRequired": false },
          "baseImage": { "id": "img", "version": "1.0.0", "sha256": "0000000000000000000000000000000000000000000000000000000000000000" },
          "resources": { "vcpu": 2, "memoryMiB": 4096, "diskGiB": 40 },
          "integration": { "clipboard": false, "usb": false, "hostMounts": [], "passthrough": [], "enhancedSession": false },
          "confirmations": ["destroy"],
          "tools": [{ "adapter": "hash-metadata", "version": "0.1.0", "side": "host" }],
          "steps": [{ "id": "hash", "type": "run", "adapter": "hash-metadata" }],
          "evidence": { "retentionDays": 30 }
        }
        """;

    private sealed class InMemoryProfileStore : IResearchProfileStore
    {
        private readonly Dictionary<string, string> raw = new(StringComparer.Ordinal);
        private readonly ProfileLoader loader = new();

        public void Add(string id, string json) => raw[id] = json;

        public IReadOnlyList<string> ListIds() => [.. raw.Keys];

        public Task<ApiResponse<Profile>> GetAsync(string id, CancellationToken cancellationToken = default)
            => throw new NotImplementedException("Not exercised.");

        public Task<ApiResponse<Profile>> LoadAsync(Stream source, CancellationToken cancellationToken = default)
            => loader.LoadAsync(source, cancellationToken);

        public Task<ApiResponse<System.Text.Json.Nodes.JsonObject>> LoadRawAsync(string id, CancellationToken cancellationToken = default)
        {
            if (!raw.TryGetValue(id, out string? json))
                return Task.FromResult(ApiResponse<System.Text.Json.Nodes.JsonObject>.Fail(
                    $"profile.notFound: no profile with id '{id}'.", kind: ApiErrorKind.NotFound));
            System.Text.Json.Nodes.JsonObject obj = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(json)!;
            return Task.FromResult(ApiResponse<System.Text.Json.Nodes.JsonObject>.Ok(obj));
        }

        public ApiResponse<Profile> Validate(Profile profile) => loader.Validate(profile);
        public ApiResponse<Profile> Validate(Profile profile, ResearchSettings settings) => loader.Validate(profile, settings);
        public IReadOnlyList<ProfileValidationFinding> ValidateAll(Profile profile, ResearchSettings? settings = null)
            => loader.ValidateAll(profile, settings);
    }

    private sealed class CountingAdapter : IToolAdapter
    {
        public CountingAdapter(string id)
        {
            Metadata = new ToolMetadata(
                Id: id, DisplayName: id, Version: "1.0.0", Side: "host",
                License: null, Verification: null, Capabilities: []);
        }
        public ToolMetadata Metadata { get; }
        public int PreflightCalls { get; private set; }
        public int RunCalls { get; private set; }
        public int CollectCalls { get; private set; }
        public int SanitizeCalls { get; private set; }
        public int CleanupCalls { get; private set; }

        public Task<ApiResponse<AdapterPreflightResult>> PreflightAsync(AdapterInput input, CancellationToken cancellationToken)
        { PreflightCalls++; return Task.FromResult(ApiResponse<AdapterPreflightResult>.Ok(new AdapterPreflightResult(true, []))); }
        public Task<ApiResponse<AdapterOutput>> RunAsync(AdapterInput input, string runDir, CancellationToken cancellationToken)
        { RunCalls++; return Task.FromResult(ApiResponse<AdapterOutput>.Ok(AdapterOutput.Empty)); }
        public Task<ApiResponse<AdapterOutput>> CollectAsync(AdapterOutput runOutput, string runDir, CancellationToken cancellationToken)
        { CollectCalls++; return Task.FromResult(ApiResponse<AdapterOutput>.Ok(runOutput)); }
        public Task<ApiResponse<AdapterOutput>> SanitizeAsync(AdapterOutput artifacts, string runDir, CancellationToken cancellationToken)
        { SanitizeCalls++; return Task.FromResult(ApiResponse<AdapterOutput>.Ok(artifacts)); }
        public Task<ApiResponse> CleanupAsync(string runDir, CancellationToken cancellationToken)
        { CleanupCalls++; return Task.FromResult(ApiResponse.Ok()); }
    }
}
