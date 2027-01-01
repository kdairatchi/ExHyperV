using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
/// MCP-level coverage for the lab surface's confirmation forwarding.
/// Rejected or missing <c>LabConfirmation</c> keys must stop at the Core
/// service: the Hyper-V backend is never touched.
/// </summary>
[TestClass]
public sealed class ResearchLabToolsTests
{
    private string workspaceRoot = string.Empty;
    private ResearchSettings settings = ResearchSettings.Default;
    private string baseImagePath = string.Empty;

    private ResearchLabService CreateService(CountingBackend backend, bool available = true)
    {
        var gate = new LabPreflightGate(readFacts: (request, _) => Task.FromResult<LabHostFacts?>(available
            ? new LabHostFacts(request, Environment.MachineName, DateTimeOffset.UtcNow,
                new HostCapabilities(true, true, 8192, 80L * 1024 * 1024 * 1024))
            : null));
        return new ResearchLabService(settings, backend, ResearchPathProbe.Instance, gate);
    }

    [TestInitialize]
    public void CreateIsolatedWorkspace()
    {
        workspaceRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-McpLabTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspaceRoot);
        baseImagePath = Path.Combine(workspaceRoot, "base.vhdx");
        File.WriteAllText(baseImagePath, "test base image");
        settings = ResearchSettings.Default with
        {
            Paths = PathConfig.Default with
            {
                Workspaces = Path.Combine(workspaceRoot, "labs"),
                Evidence = Path.Combine(workspaceRoot, "evidence"),
                BaseImages = workspaceRoot,
            },
        };
    }

    [TestCleanup]
    public void RemoveIsolatedWorkspace()
    {
        try { Directory.Delete(workspaceRoot, recursive: true); } catch { /* best-effort */ }
    }

    [TestMethod]
    [DataRow("vmName")]
    [DataRow("differencingDiskPath")]
    public async Task Destroy_WithMismatchedResource_DoesNotReachBackend(string field)
    {
        CountingBackend backend = new();
        ResearchLabService service = CreateService(backend);
        ResearchLabTools tools = new(service, new ProfileResolver(new ProfileLoader()));
        Lab lab = await ProvisionLab(service);
        Lab other = await ProvisionLab(service);
        string manifestPath = Path.Combine(settings.Paths.Workspaces, lab.LabId, "lab.json");
        JsonObject manifest = JsonNode.Parse(await File.ReadAllTextAsync(manifestPath))!.AsObject();
        manifest[field] = field == "vmName" ? other.VmName : other.DifferencingDiskPath;
        await File.WriteAllTextAsync(manifestPath, manifest.ToJsonString());

        CallToolResult result = await tools.Destroy(lab.LabId, confirmationKey: "destroy");

        Assert.IsTrue(result.IsError == true);
        StringAssert.Contains(result.StructuredContent!.Value.GetRawText(), "lab.resource.identityMismatch");
        Assert.AreEqual(0, backend.VmsDestroyed.Count);
        Assert.AreEqual(0, backend.DisksDeleted.Count);
        Assert.IsTrue(File.Exists(manifestPath));
        Assert.IsTrue((await service.GetAsync(other.LabId)).Success);
    }

    [TestMethod]
    public async Task Destroy_WithCorrectKey_UsesTheProvisionedVmGuid()
    {
        CountingBackend backend = new();
        ResearchLabService service = CreateService(backend);
        ResearchLabTools tools = new(service, new ProfileResolver(new ProfileLoader()));
        Lab lab = await ProvisionLab(service);

        CallToolResult result = await tools.Destroy(lab.LabId, confirmationKey: "destroy", acknowledgedBy: "tester");

        Assert.IsFalse(result.IsError == true, "Correct key must succeed.");
        Assert.AreEqual(1, backend.VmsDestroyed.Count, "Backend must see one destroy for the correct key.");
        Assert.AreEqual(lab.Resources!.VmId, backend.VmsDestroyed[0]);
    }

    [TestMethod]
    public async Task Destroy_WithWrongKey_NeverReachesBackend()
    {
        CountingBackend backend = new();
        ResearchLabService service = CreateService(backend);
        ResearchLabTools tools = new(service, new ProfileResolver(new ProfileLoader()));
        Lab lab = await ProvisionLab(service);

        CallToolResult result = await tools.Destroy(lab.LabId, confirmationKey: "start", acknowledgedBy: null);

        Assert.IsTrue(result.IsError == true, "Wrong confirmation key must fail at the MCP boundary.");
        Assert.AreEqual(0, backend.VmsDestroyed.Count, "Backend must not see a destroy when the key is rejected.");
    }

    [TestMethod]
    public async Task Destroy_WithEmptyKey_NeverReachesBackend()
    {
        CountingBackend backend = new();
        ResearchLabService service = CreateService(backend);
        ResearchLabTools tools = new(service, new ProfileResolver(new ProfileLoader()));
        Lab lab = await ProvisionLab(service);

        CallToolResult result = await tools.Destroy(lab.LabId, confirmationKey: "", acknowledgedBy: null);

        Assert.IsTrue(result.IsError == true, "Empty confirmation key must fail.");
        Assert.AreEqual(0, backend.VmsDestroyed.Count, "Backend must not see a destroy when confirmation is missing.");
    }

    [TestMethod]
    public async Task CheckpointRestore_WithWrongKey_NeverReachesBackend()
    {
        CountingBackend backend = new();
        ResearchLabService service = CreateService(backend);
        ResearchLabTools tools = new(service, new ProfileResolver(new ProfileLoader()));
        Lab lab = await ProvisionLab(service);
        LabCheckpoint ckpt = (await service.CreateCheckpointAsync(lab.LabId, "pre")).Data!;

        CallToolResult result = await tools.CheckpointRestore(lab.LabId, ckpt.Id, confirmationKey: "destroy", acknowledgedBy: null);

        Assert.IsTrue(result.IsError == true);
        Assert.AreEqual(0, backend.CheckpointsRestored.Count, "Backend must not see a restore when the key is wrong.");
    }

    [TestMethod]
    public async Task CheckpointRestore_WithCorrectKey_ForwardsAndReachesBackend()
    {
        CountingBackend backend = new();
        ResearchLabService service = CreateService(backend);
        ResearchLabTools tools = new(service, new ProfileResolver(new ProfileLoader()));
        Lab lab = await ProvisionLab(service);
        LabCheckpoint ckpt = (await service.CreateCheckpointAsync(lab.LabId, "pre")).Data!;

        CallToolResult result = await tools.CheckpointRestore(lab.LabId, ckpt.Id, confirmationKey: "restore", acknowledgedBy: "tester");

        Assert.IsFalse(result.IsError == true);
        Assert.AreEqual(1, backend.CheckpointsRestored.Count);
    }

    [TestMethod]
    public async Task CheckpointDelete_WithWrongKey_NeverReachesBackend()
    {
        CountingBackend backend = new();
        ResearchLabService service = CreateService(backend);
        ResearchLabTools tools = new(service, new ProfileResolver(new ProfileLoader()));
        Lab lab = await ProvisionLab(service);
        LabCheckpoint ckpt = (await service.CreateCheckpointAsync(lab.LabId, "pre")).Data!;

        CallToolResult result = await tools.CheckpointDelete(lab.LabId, ckpt.Id, confirmationKey: "destroy", acknowledgedBy: null);

        Assert.IsTrue(result.IsError == true);
        Assert.AreEqual(0, backend.CheckpointsDeleted.Count, "Backend must not see a delete when the key is wrong.");
    }

    [TestMethod]
    public async Task CheckpointDelete_WithCorrectKey_ForwardsAndReachesBackend()
    {
        CountingBackend backend = new();
        ResearchLabService service = CreateService(backend);
        ResearchLabTools tools = new(service, new ProfileResolver(new ProfileLoader()));
        Lab lab = await ProvisionLab(service);
        LabCheckpoint ckpt = (await service.CreateCheckpointAsync(lab.LabId, "pre")).Data!;

        CallToolResult result = await tools.CheckpointDelete(lab.LabId, ckpt.Id, confirmationKey: "deleteCheckpoint", acknowledgedBy: "tester");

        Assert.IsFalse(result.IsError == true);
        Assert.AreEqual(1, backend.CheckpointsDeleted.Count);
    }

    [TestMethod]
    public void Research_Toolset_Exposes_All_Eleven_Lab_Tools_And_Three_Profile_Tools()
    {
        string[] expectedLab =
        [
            "research_lab_plan",
            "research_lab_create",
            "research_lab_start",
            "research_lab_stop",
            "research_lab_destroy",
            "research_lab_get",
            "research_lab_list",
            "research_lab_checkpoint_create",
            "research_lab_checkpoint_list",
            "research_lab_checkpoint_restore",
            "research_lab_checkpoint_delete",
        ];
        string[] expectedProfile =
        [
            "research_profile_list",
            "research_profile_get",
            "research_profile_resolve",
        ];

        var options = McpLaunchOptions.Parse(["--toolsets", "research", "--access", "manage", "--loading", "all", "--profile", "full"]);
        var names = options.Definitions.Select(d => d.Name).ToHashSet(StringComparer.Ordinal);

        foreach (string expected in expectedLab)
            Assert.IsTrue(names.Contains(expected), $"research toolset missing lab tool: {expected}");
        foreach (string expected in expectedProfile)
            Assert.IsTrue(names.Contains(expected), $"research toolset missing profile tool: {expected}");
    }

    [TestMethod]
    public async Task List_ReturnsLabIds_FromRealService()
    {
        CountingBackend backend = new();
        ResearchLabService service = CreateService(backend);
        ResearchLabTools tools = new(service, new ProfileResolver(new ProfileLoader()));
        Lab lab1 = await ProvisionLab(service);
        Lab lab2 = await ProvisionLab(service);

        CallToolResult result = await tools.List();

        Assert.IsFalse(result.IsError == true);
        // Both lab ids must appear in the structured content.
        string raw = result.StructuredContent!.Value.GetRawText();
        StringAssert.Contains(raw, lab1.LabId);
        StringAssert.Contains(raw, lab2.LabId);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RegisteredCreate_UsesCoreAdmissionGate(bool available)
    {
        CountingBackend backend = new();
        ResearchLabService service = CreateService(backend, available);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath)).Data!;
        var tools = new ResearchLabTools(service, new ProfileResolver(new ProfileLoader()));
        await using var services = new ServiceCollection()
            .AddSingleton(tools)
            .AddSingleton(_ => new InvocationJournal(Path.Combine(workspaceRoot, "requests")))
            .BuildServiceProvider();
        var options = new McpServerOptions();
        await using var server = McpServer.Create(new StdioServerTransport(options), options, serviceProvider: services);
        var launch = McpLaunchOptions.Parse(["--toolsets", "research", "--access", "manage", "--loading", "all"]);
        var tool = ToolRegistry.Create(launch).Single(t => t.ProtocolTool.Name == "research_lab_create");
        var request = new RequestContext<CallToolRequestParams>(server, new JsonRpcRequest { Method = "tools/call" }, new()
        {
            Name = tool.ProtocolTool.Name,
            Arguments = new Dictionary<string, JsonElement> { ["labId"] = JsonSerializer.SerializeToElement(planned.LabId) },
        });

        var result = await tool.InvokeAsync(request);

        Assert.AreEqual(available, result.StructuredContent!.Value.GetProperty("success").GetBoolean(),
            result.StructuredContent.Value.GetRawText());
        if (available)
        {
            Assert.AreEqual("Provisioned", result.StructuredContent.Value.GetProperty("data").GetProperty("state").GetString());
            CollectionAssert.AreEqual(new[] { "disk", "vm" }, backend.ProvisionSteps);
        }
        else
        {
            StringAssert.Contains(result.StructuredContent.Value.GetRawText(), "lab.preflight.missing");
            Assert.IsEmpty(backend.ProvisionSteps);
        }
    }

    private async Task<Lab> ProvisionLab(ResearchLabService service)
    {
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: baseImagePath)).Data!;
        ApiResponse<Lab> provisioned = await service.CreateAsync(planned.LabId);
        Assert.IsTrue(provisioned.Success, provisioned.Error);
        return provisioned.Data!;
    }

    private static ResolvedProfile BuildResolved()
    {
        Profile profile = new()
        {
            SchemaVersion = "0.1.0",
            Id = "windows-binary-triage",
            Revision = 1,
            Name = "Lab Fixture",
            OsFamily = "windows",
            Isolation = new ProfileIsolation { Mode = "offline", ScopeRequired = false },
            BaseImage = new ProfileBaseImage { Id = "img-x", Version = "1.0.0", Sha256 = new string('0', 64) },
            Resources = new ProfileResources { Vcpu = 2, MemoryMiB = 4096, DiskGiB = 40 },
            Integration = new ProfileIntegration
            {
                Clipboard = false,
                Usb = false,
                HostMounts = [],
                Passthrough = [],
                EnhancedSession = false,
            },
            Confirmations = ["start", "destroy"],
            Tools = [new ProfileTool { Adapter = "noop", Version = "1.0.0", Side = "host" }],
            Steps = [new ProfileStep { Id = "s1", Type = "preflight" }],
            Evidence = new ProfileEvidence { RetentionDays = 30 },
        };
        return new ResolvedProfile(profile, Sha256: new string('a', 64), ExtendsChain: ["windows-binary-triage"]);
    }

    private sealed class CountingBackend : ILabHyperVBackend
    {
        public Task<ApiResponse> VerifyOwnershipAsync(Lab lab, bool allowMissing, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse.Ok());

        public List<string> ProvisionSteps { get; } = [];
        public List<Guid> VmsDestroyed { get; } = [];
        public List<string> DisksDeleted { get; } = [];
        public List<(Guid Vm, Guid Id)> CheckpointsRestored { get; } = [];
        public List<(Guid Vm, Guid Id)> CheckpointsDeleted { get; } = [];
        private readonly Dictionary<Guid, List<BackendCheckpoint>> ckptsByVm = new();

        public Task<ApiResponse> CreateDifferencingDiskAsync(string baseImagePath, string diffDiskPath, CancellationToken cancellationToken = default)
        {
            ProvisionSteps.Add("disk");
            return Task.FromResult(ApiResponse.Ok());
        }
        public Task<ApiResponse<LabResourceBinding>> CreateVmAsync(string vmName, string diffDiskPath, int vcpu, int memoryMiB, string? switchId, CancellationToken cancellationToken = default)
        {
            ProvisionSteps.Add("vm");
            return Task.FromResult(ApiResponse<LabResourceBinding>.Ok(new(Guid.NewGuid(), "fixture-disk")));
        }
        public Task<ApiResponse> StartVmAsync(Guid vmId, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse.Ok());
        public Task<ApiResponse> StopVmAsync(Guid vmId, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse.Ok());
        public Task<ApiResponse> DestroyVmAsync(Guid vmId, CancellationToken cancellationToken = default)
        {
            VmsDestroyed.Add(vmId);
            return Task.FromResult(ApiResponse.Ok());
        }
        public Task<ApiResponse> DeleteDiskAsync(string diskPath, CancellationToken cancellationToken = default)
        {
            DisksDeleted.Add(diskPath);
            return Task.FromResult(ApiResponse.Ok());
        }
        public Task<ApiResponse<Guid>> CreateCheckpointAsync(Guid vmId, string checkpointName, LabCheckpointKind kind, CancellationToken cancellationToken = default)
        {
            Guid id = Guid.NewGuid();
            if (!ckptsByVm.TryGetValue(vmId, out var list)) ckptsByVm[vmId] = list = [];
            list.Add(new BackendCheckpoint(id, checkpointName, DateTimeOffset.UtcNow, ParentId: null, kind));
            return Task.FromResult(ApiResponse<Guid>.Ok(id));
        }
        public Task<ApiResponse<IReadOnlyList<BackendCheckpoint>>> ListCheckpointsAsync(Guid vmId, CancellationToken cancellationToken = default)
        {
            if (!ckptsByVm.TryGetValue(vmId, out var list)) list = [];
            IReadOnlyList<BackendCheckpoint> ro = [.. list];
            return Task.FromResult(ApiResponse<IReadOnlyList<BackendCheckpoint>>.Ok(ro));
        }
        public Task<ApiResponse> RestoreCheckpointAsync(Guid vmId, Guid checkpointId, CancellationToken cancellationToken = default)
        {
            CheckpointsRestored.Add((vmId, checkpointId));
            return Task.FromResult(ApiResponse.Ok());
        }
        public Task<ApiResponse> DeleteCheckpointAsync(Guid vmId, Guid checkpointId, CancellationToken cancellationToken = default)
        {
            CheckpointsDeleted.Add((vmId, checkpointId));
            if (ckptsByVm.TryGetValue(vmId, out var list)) list.RemoveAll(c => c.Id == checkpointId);
            return Task.FromResult(ApiResponse.Ok());
        }
    }
}
