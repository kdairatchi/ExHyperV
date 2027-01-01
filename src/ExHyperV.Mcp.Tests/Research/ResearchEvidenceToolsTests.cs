using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Mcp.Hosting;
using ExHyperV.Mcp.Tools;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace ExHyperV.Mcp.Tests.Research;

/// <summary>
/// End-to-end integration of the T10d evidence surface. Uses the real
/// ResearchRunService + real HashMetadataAdapter + real runner + real
/// writer and verifier against a controlled temp evidence directory.
/// Proves: real artifacts are produced, finalization commits them,
/// verification is clean, and byte-level tampering is detected
/// distinctly from a missing file.
/// </summary>
[TestClass]
public sealed class ResearchEvidenceToolsTests
{
    [TestMethod]
    public void Research_Toolset_Exposes_Both_Evidence_Tools()
    {
        string[] expected = ["research_evidence_finalize", "research_evidence_verify"];
        var options = McpLaunchOptions.Parse(["--toolsets", "research", "--access", "manage", "--loading", "all", "--profile", "full"]);
        var names = options.Definitions.Select(d => d.Name).ToHashSet(StringComparer.Ordinal);
        foreach (string t in expected)
            Assert.IsTrue(names.Contains(t), $"research toolset missing evidence tool: {t}");
    }

    [TestMethod]
    public async Task EndToEnd_RealAdapter_FinalizeCommits_VerifyClean_TamperDetectedDistinctFromMissing()
    {
        string workspaceRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-EvT10d", Guid.NewGuid().ToString("N"));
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
            string subjectPath = Path.Combine(workspaceRoot, "subject.bin");
            await File.WriteAllBytesAsync(subjectPath, Encoding.UTF8.GetBytes("Sample bytes to hash."));

            InMemoryProfileStore store = new();
            store.Add("fixture", ProfileJson());
            ProfileResolver resolver = new(store);
            ResearchRunService runSvc = new(settings);
            ResearchCompletionStore completionStore = new(settings);
            ToolAdapterRegistry registry = new([new HashMetadataAdapter()]);
            ResearchAdapterRunner runner = new(runSvc, registry, completionStore);
            ResearchEvidenceService evidenceSvc = new(
                runSvc, completionStore,
                new ResearchEvidenceBundleWriter(),
                new ResearchEvidenceVerifier(),
                settings);
            ResearchEvidenceTools evidenceTools = new(evidenceSvc);
            ResearchRunTools runTools = new(runSvc, runner, resolver, settings);

            // Plan + execute end-to-end using the run MCP tools.
            var plan = await runTools.Plan("fixture", "lab-x");
            string runId = plan.StructuredContent!.Value.GetProperty("runId").GetString()!;
            var exec = await runTools.Execute(runId, subjectPath);
            Assert.IsFalse(exec.IsError == true, exec.StructuredContent?.GetRawText());

            // A structurally valid Completion from a different run must refuse publication.
            string bundleRoot = Path.Combine(settings.Paths.Evidence, runId);
            string completionPath = Path.Combine(bundleRoot, ResearchCompletionStore.CompletionFileName);
            string original = await File.ReadAllTextAsync(completionPath);
            JsonObject completion = JsonNode.Parse(original)!.AsObject();
            completion["runId"] = Guid.CreateVersion7().ToString("D");
            await File.WriteAllTextAsync(completionPath, completion.ToJsonString());
            var mismatch = await evidenceTools.Finalize(runId);
            Assert.IsTrue(mismatch.IsError == true);
            StringAssert.Contains(mismatch.StructuredContent!.Value.GetRawText(), "completion.identity.mismatch");
            Assert.IsFalse(File.Exists(Path.Combine(bundleRoot, ResearchEvidenceBundleWriter.ManifestSha256FileName)));
            await File.WriteAllTextAsync(completionPath, original);

            // Finalize: must commit the bundle and return a receipt.
            var finalizeResult = await evidenceTools.Finalize(runId);
            Assert.IsFalse(finalizeResult.IsError == true, finalizeResult.StructuredContent?.GetRawText());
            Assert.IsTrue(File.Exists(Path.Combine(bundleRoot, ResearchEvidenceBundleWriter.ManifestSha256FileName)),
                "After finalize the commit witness must exist.");

            // Verify: clean bundle verifies.
            var verifyClean = await evidenceTools.Verify(runId);
            Assert.IsFalse(verifyClean.IsError == true, verifyClean.StructuredContent?.GetRawText());
            string cleanJson = verifyClean.StructuredContent!.Value.GetRawText();
            StringAssert.Contains(cleanJson, "\"checksumVerified\":true");
            StringAssert.Contains(cleanJson, "\"provenanceVerified\":null");

            // Tamper: rewrite an artifact byte-for-byte to an unexpected value.
            string[] artifacts = Directory.GetFiles(bundleRoot, "*.json", SearchOption.AllDirectories);
            string hashArtifact = artifacts.First(p => p.Contains("hash-metadata", StringComparison.Ordinal));
            await File.WriteAllTextAsync(hashArtifact, "{\"tampered\":true}");

            var verifyDirty = await evidenceTools.Verify(runId);
            Assert.IsFalse(verifyDirty.IsError == true, verifyDirty.StructuredContent?.GetRawText());
            string dirtyJson = verifyDirty.StructuredContent!.Value.GetRawText();
            StringAssert.Contains(dirtyJson, "\"checksumVerified\":false",
                "After tampering an artifact's bytes, integrity must fail.");
            StringAssert.Contains(dirtyJson, "Mismatch",
                "The tampered file must appear in Files with Status Mismatch.");

            // Separately: delete a listed file to prove Missing is distinct from Mismatch.
            File.Delete(hashArtifact);
            var verifyMissing = await evidenceTools.Verify(runId);
            string missingJson = verifyMissing.StructuredContent!.Value.GetRawText();
            StringAssert.Contains(missingJson, "Missing",
                "A removed listed file must appear in Files with Status Missing, distinct from Mismatch.");
        }
        finally
        {
            try { Directory.Delete(workspaceRoot, recursive: true); } catch { /* best-effort */ }
        }
    }

    [TestMethod]
    public async Task Finalize_WithoutRun_FailsFastWithRunNotFound_DoesNotWriteBundle()
    {
        string workspaceRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-EvT10d", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspaceRoot);
        try
        {
            ResearchSettings settings = ResearchSettings.Default with
            {
                Paths = PathConfig.Default with { Evidence = Path.Combine(workspaceRoot, "evidence") },
            };
            ResearchRunService runSvc = new(settings);
            ResearchCompletionStore completionStore = new(settings);
            ResearchEvidenceService svc = new(
                runSvc, completionStore,
                new ResearchEvidenceBundleWriter(),
                new ResearchEvidenceVerifier(),
                settings);
            ResearchEvidenceTools tools = new(svc);

            var result = await tools.Finalize("nonexistent-run-id");

            Assert.IsTrue(result.IsError == true, "Finalize for an unknown runId must fail.");
            StringAssert.Contains(result.StructuredContent!.Value.GetRawText(), "run.notFound");
            Assert.IsFalse(Directory.Exists(Path.Combine(settings.Paths.Evidence, "nonexistent-run-id")),
                "No bundle directory must be created for a run that does not exist.");
        }
        finally
        {
            try { Directory.Delete(workspaceRoot, recursive: true); } catch { /* best-effort */ }
        }
    }

    [TestMethod]
    public async Task RegisteredVerify_UnsafeEntryReturnsStructuredChecksumFailure()
    {
        string root = Fakes.TestStorage.CreatePath();
        try
        {
            const string runId = "verify-fixture";
            var settings = ResearchSettings.Default with
            {
                Paths = PathConfig.Default with { Evidence = root },
            };
            string bundle = Directory.CreateDirectory(Path.Combine(root, runId)).FullName;
            // Both paths live under the test-owned temporary root.
            await File.WriteAllTextAsync(Path.Combine(root, "sibling.txt"), "abc");
            const string hash = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
            await File.WriteAllTextAsync(Path.Combine(bundle, "manifest.sha256"), $"{hash}  ../sibling.txt");

            await using var services = new ServiceCollection()
                .AddSingleton(new ResearchEvidenceTools(new ResearchEvidenceService(
                    new ResearchRunService(settings), new ResearchCompletionStore(settings),
                    new ResearchEvidenceBundleWriter(), new ResearchEvidenceVerifier(), settings)))
                .BuildServiceProvider();
            var options = new McpServerOptions();
            await using var server = McpServer.Create(new StdioServerTransport(options), options, serviceProvider: services);
            var launch = McpLaunchOptions.Parse(["--toolsets", "research", "--access", "read", "--loading", "all"]);
            var tool = ToolRegistry.Create(launch).Single(t => t.ProtocolTool.Name == "research_evidence_verify");
            var request = new RequestContext<CallToolRequestParams>(server, new JsonRpcRequest { Method = "tools/call" }, new()
            {
                Name = tool.ProtocolTool.Name,
                Arguments = new Dictionary<string, JsonElement> { ["runId"] = JsonSerializer.SerializeToElement(runId) },
            });

            var result = await tool.InvokeAsync(request);

            Assert.IsFalse(result.IsError == true, result.StructuredContent?.GetRawText());
            var reply = result.StructuredContent!.Value;
            Assert.IsTrue(reply.GetProperty("success").GetBoolean());
            var data = reply.GetProperty("data");
            Assert.IsFalse(data.GetProperty("checksumVerified").GetBoolean());
            Assert.AreEqual(0, data.GetProperty("files").GetArrayLength());
            Assert.AreEqual("bundle.manifest.entryEscape", data.GetProperty("problems")[0].GetProperty("code").GetString());
        }
        finally
        {
            Fakes.TestStorage.Delete(root);
        }
    }

    private static string ProfileJson() => """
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
          "confirmations": [],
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
            var obj = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(json)!;
            return Task.FromResult(ApiResponse<System.Text.Json.Nodes.JsonObject>.Ok(obj));
        }
        public ApiResponse<Profile> Validate(Profile profile) => loader.Validate(profile);
        public ApiResponse<Profile> Validate(Profile profile, ResearchSettings settings) => loader.Validate(profile, settings);
        public IReadOnlyList<ProfileValidationFinding> ValidateAll(Profile profile, ResearchSettings? settings = null)
            => loader.ValidateAll(profile, settings);
    }
}
