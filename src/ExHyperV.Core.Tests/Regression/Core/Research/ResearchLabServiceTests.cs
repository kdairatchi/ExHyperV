using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// Lab lifecycle: plan → create (with partial-failure cleanup) → start → stop
/// → destroy. Networked profiles are refused until the scope ticket lands.
/// Destroy requires a <c>destroy</c>-keyed <see cref="LabConfirmation"/>.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ResearchLabServiceTests
{
    private string workspaceRoot = string.Empty;
    private ResearchSettings settings = ResearchSettings.Default;

    [TestInitialize]
    public void CreateIsolatedWorkspace()
    {
        workspaceRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-LabTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspaceRoot);
        settings = ResearchSettings.Default with
        {
            Paths = PathConfig.Default with
            {
                Workspaces = Path.Combine(workspaceRoot, "labs"),
                Evidence = Path.Combine(workspaceRoot, "evidence"),
            },
        };
    }

    [TestCleanup]
    public void RemoveIsolatedWorkspace()
    {
        try { Directory.Delete(workspaceRoot, recursive: true); } catch { /* best-effort */ }
    }

    [TestMethod]
    public async Task Plan_CreatesManifestInPlanningState_PinningResources()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);

        Lab lab = (await service.PlanAsync(BuildResolved(), baseImagePath: "C:\\fake.vhdx", displayName: "My Lab")).Data!;

        Assert.AreEqual(LabState.Planning, lab.State);
        Assert.AreEqual("My Lab", lab.DisplayName);
        Assert.AreEqual(2, lab.Vcpu);
        Assert.AreEqual(4096, lab.MemoryMiB);
        Assert.IsNull(lab.SwitchId, "Offline profile must plan without a switch.");
        string manifest = Path.Combine(settings.Paths.Workspaces, lab.LabId, "lab.json");
        Assert.IsTrue(File.Exists(manifest));
    }

    [TestMethod]
    public async Task Create_HappyPath_ProvisionsDiskAndVm_TransitionsToProvisioned()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: "C:\\fake.vhdx")).Data!;

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(LabState.Provisioned, result.Data!.State);
        Assert.AreEqual(1, backend.DisksCreated.Count);
        Assert.AreEqual(1, backend.VmsCreated.Count);
        Assert.AreEqual(planned.VmName, backend.VmsCreated[0]);
    }

    [TestMethod]
    public async Task Create_NetworkedProfile_FailsClosed_UntilScopeTicketLands()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab planned = (await service.PlanAsync(BuildResolved("windows-binary-triage-networked"), baseImagePath: "C:\\fake.vhdx")).Data!;

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.Unsupported, result.ErrorKind);
        StringAssert.Contains(result.Error!, "lab.scope.notImplemented");
        Assert.AreEqual(0, backend.DisksCreated.Count, "Must refuse before touching Hyper-V.");

        Lab reloaded = (await service.GetAsync(planned.LabId)).Data!;
        Assert.AreEqual(LabState.Errored, reloaded.State);
    }

    [TestMethod]
    public async Task Create_CustomIdWithNetworkedMode_StillFailsClosed()
    {
        // The real safety gap profile-id-suffix matching missed: a user overlay
        // with an arbitrary id and isolation.mode: "networked" must still refuse.
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab planned = (await service.PlanAsync(BuildResolvedWithMode("my-custom-overlay", "networked"),
            baseImagePath: "C:\\fake.vhdx")).Data!;

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success, "A custom id with networked mode must fail just like the built-in -networked suffix.");
        Assert.AreEqual(ApiErrorKind.Unsupported, result.ErrorKind);
        StringAssert.Contains(result.Error!, "lab.scope.notImplemented");
    }

    [TestMethod]
    public async Task Create_VmCreationFails_CleansUpDiffDisk_AndTransitionsToErrored()
    {
        StubBackend backend = new() { FailOnVmCreate = true };
        ResearchLabService service = new(settings, backend);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: "C:\\fake.vhdx")).Data!;

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success);
        Lab reloaded = (await service.GetAsync(planned.LabId)).Data!;
        Assert.AreEqual(LabState.Errored, reloaded.State);
        Assert.AreEqual(1, backend.DisksCreated.Count);
        Assert.AreEqual(1, backend.DisksDeleted.Count,
            "Partial-failure cleanup must remove the diff disk that was created.");
        Assert.AreEqual(backend.DisksCreated[0], backend.DisksDeleted[0]);
        StringAssert.Contains(reloaded.StateReason!, "lab.vm.createFailed");
    }

    [TestMethod]
    public async Task Create_DiffDiskFails_NoVmAttempt_TransitionsToErrored()
    {
        StubBackend backend = new() { FailOnDiskCreate = true };
        ResearchLabService service = new(settings, backend);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: "C:\\fake.vhdx")).Data!;

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(0, backend.VmsCreated.Count, "Must not try to create a VM when the disk failed.");
        Lab reloaded = (await service.GetAsync(planned.LabId)).Data!;
        Assert.AreEqual(LabState.Errored, reloaded.State);
        StringAssert.Contains(reloaded.StateReason!, "lab.disk.createFailed");
    }

    [TestMethod]
    public async Task StartStop_TransitionsStatesAndCallsBackend()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab provisioned = await ProvisionLab(service, backend);

        Lab running = (await service.StartAsync(provisioned.LabId)).Data!;
        Assert.AreEqual(LabState.Running, running.State);
        Assert.AreEqual(1, backend.VmsStarted.Count);

        Lab stopped = (await service.StopAsync(provisioned.LabId)).Data!;
        Assert.AreEqual(LabState.Stopped, stopped.State);
        Assert.AreEqual(1, backend.VmsStopped.Count);
    }

    [TestMethod]
    public async Task Destroy_WithoutConfirmation_Fails()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab provisioned = await ProvisionLab(service, backend);

        ApiResponse<Lab> result = await service.DestroyAsync(provisioned.LabId,
            new LabConfirmation("something-else", DateTime.UtcNow));

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "lab.destroy.confirmationKey.required");
        Assert.AreEqual(0, backend.VmsDestroyed.Count);
    }

    [TestMethod]
    public async Task Destroy_WithConfirmation_DeletesVmDiskAndWorkspace()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab provisioned = await ProvisionLab(service, backend);

        ApiResponse<Lab> result = await service.DestroyAsync(provisioned.LabId,
            new LabConfirmation("destroy", DateTime.UtcNow));

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(LabState.Destroyed, result.Data!.State);
        Assert.AreEqual(1, backend.VmsDestroyed.Count);
        Assert.AreEqual(1, backend.DisksDeleted.Count);
    }

    [TestMethod]
    public async Task Destroy_Idempotent_SecondCallSucceedsOnDestroyedLab()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab provisioned = await ProvisionLab(service, backend);
        LabConfirmation confirm = new("destroy", DateTime.UtcNow);

        ApiResponse<Lab> first = await service.DestroyAsync(provisioned.LabId, confirm);
        ApiResponse<Lab> second = await service.DestroyAsync(provisioned.LabId, confirm);

        Assert.IsTrue(first.Success && second.Success);
        Assert.AreEqual(LabState.Destroyed, second.Data!.State);
        Assert.AreEqual(1, backend.VmsDestroyed.Count,
            "Idempotent destroy must not re-call the backend after already Destroyed.");
    }

    [TestMethod]
    public async Task Destroy_NeverTouchesBaseImage()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: "C:\\the-base.vhdx")).Data!;
        await service.CreateAsync(planned.LabId);

        await service.DestroyAsync(planned.LabId, new LabConfirmation("destroy", DateTime.UtcNow));

        CollectionAssert.DoesNotContain(backend.DisksDeleted, "C:\\the-base.vhdx",
            "Destroy must leave the researcher's base image untouched.");
    }

    [TestMethod]
    public async Task Start_FromPlanning_FailsWrongState()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: "C:\\fake.vhdx")).Data!;

        ApiResponse<Lab> result = await service.StartAsync(planned.LabId);

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "lab.start.wrongState");
    }

    [TestMethod]
    public async Task Get_UnknownLab_FailsNotFound()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);

        ApiResponse<Lab> result = await service.GetAsync("bogus-id");

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.NotFound, result.ErrorKind);
    }

    [TestMethod]
    public async Task ListIds_ReturnsLabsSortedById()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab a = (await service.PlanAsync(BuildResolved("a"), baseImagePath: "C:\\fake.vhdx")).Data!;
        await Task.Delay(5);
        Lab b = (await service.PlanAsync(BuildResolved("b"), baseImagePath: "C:\\fake.vhdx")).Data!;

        IReadOnlyList<string> ids = service.ListIds();

        Assert.AreEqual(2, ids.Count);
        Assert.AreEqual(a.LabId, ids[0]);
        Assert.AreEqual(b.LabId, ids[1]);
    }

    [TestMethod]
    public async Task CreateCheckpoint_OnProvisionedLab_Succeeds_AndHyperVIdIsReturned()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab lab = await ProvisionLab(service, backend);

        ApiResponse<LabCheckpoint> result = await service.CreateCheckpointAsync(lab.LabId, "pre-detonation");

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual("pre-detonation", result.Data!.Name);
        Assert.AreEqual(LabCheckpointKind.Standard, result.Data.Kind);
        Assert.AreNotEqual(Guid.Empty, result.Data.Id);
        Assert.AreEqual(1, backend.CheckpointsCreated.Count);
        Assert.AreEqual(lab.Resources!.VmId, backend.CheckpointsCreated[0].Vm);
    }

    [TestMethod]
    public async Task CreateCheckpoint_OnPlanningState_FailsWithInvalidState()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: "C:\\fake.vhdx")).Data!;

        ApiResponse<LabCheckpoint> result = await service.CreateCheckpointAsync(planned.LabId, "early");

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.InvalidState, result.ErrorKind);
        StringAssert.Contains(result.Error!, "lab.checkpoint.wrongState");
    }

    [TestMethod]
    public async Task CreateCheckpoint_AtLimit_FailsWithLimitReached()
    {
        // Tighten the cap via settings so the test doesn't need 8 iterations.
        settings = settings with { Limits = settings.Limits with { MaxCheckpointsPerLab = 2 } };
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab lab = await ProvisionLab(service, backend);

        Assert.IsTrue((await service.CreateCheckpointAsync(lab.LabId, "a")).Success);
        Assert.IsTrue((await service.CreateCheckpointAsync(lab.LabId, "b")).Success);

        ApiResponse<LabCheckpoint> blocked = await service.CreateCheckpointAsync(lab.LabId, "c");

        Assert.IsFalse(blocked.Success);
        Assert.AreEqual(ApiErrorKind.InvalidState, blocked.ErrorKind);
        StringAssert.Contains(blocked.Error!, "lab.checkpoint.limitReached");
    }

    [TestMethod]
    public async Task CreateCheckpoint_DuplicateName_FailsWithConflict()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab lab = await ProvisionLab(service, backend);
        Assert.IsTrue((await service.CreateCheckpointAsync(lab.LabId, "clean")).Success);

        ApiResponse<LabCheckpoint> dup = await service.CreateCheckpointAsync(lab.LabId, "clean");

        Assert.IsFalse(dup.Success);
        Assert.AreEqual(ApiErrorKind.Conflict, dup.ErrorKind);
        StringAssert.Contains(dup.Error!, "lab.checkpoint.nameConflict");
    }

    [TestMethod]
    public async Task ListCheckpoints_ReturnsBackendRows_MappedToLabCheckpoint()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab lab = await ProvisionLab(service, backend);
        await service.CreateCheckpointAsync(lab.LabId, "a");
        await service.CreateCheckpointAsync(lab.LabId, "b");

        ApiResponse<IReadOnlyList<LabCheckpoint>> list = await service.ListCheckpointsAsync(lab.LabId);

        Assert.IsTrue(list.Success, list.Error);
        Assert.AreEqual(2, list.Data!.Count);
        CollectionAssert.AreEquivalent(new[] { "a", "b" }, list.Data.Select(c => c.Name).ToArray());
    }

    [TestMethod]
    public async Task RestoreCheckpoint_WithRestoreKey_PinsRestoredFromCheckpointId()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab lab = await ProvisionLab(service, backend);
        LabCheckpoint ckpt = (await service.CreateCheckpointAsync(lab.LabId, "pre")).Data!;

        ApiResponse<Lab> restored = await service.RestoreCheckpointAsync(
            lab.LabId, ckpt.Id, new LabConfirmation("restore", DateTime.UtcNow));

        Assert.IsTrue(restored.Success, restored.Error);
        Assert.AreEqual(ckpt.Id, restored.Data!.RestoredFromCheckpointId);
        Assert.AreEqual(1, backend.CheckpointsRestored.Count);
        Assert.AreEqual(ckpt.Id, backend.CheckpointsRestored[0].Id);
    }

    [TestMethod]
    public async Task RestoreCheckpoint_WithWrongConfirmationKey_FailsWithInvalidArgument()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab lab = await ProvisionLab(service, backend);
        LabCheckpoint ckpt = (await service.CreateCheckpointAsync(lab.LabId, "pre")).Data!;

        ApiResponse<Lab> result = await service.RestoreCheckpointAsync(
            lab.LabId, ckpt.Id, new LabConfirmation("destroy", DateTime.UtcNow));

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.InvalidArgument, result.ErrorKind);
        StringAssert.Contains(result.Error!, "confirmationKey.required");
        Assert.AreEqual(0, backend.CheckpointsRestored.Count);
    }

    [TestMethod]
    public async Task DeleteCheckpoint_WithDeleteCheckpointKey_Succeeds()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab lab = await ProvisionLab(service, backend);
        LabCheckpoint ckpt = (await service.CreateCheckpointAsync(lab.LabId, "pre")).Data!;

        ApiResponse result = await service.DeleteCheckpointAsync(
            lab.LabId, ckpt.Id, new LabConfirmation("deleteCheckpoint", DateTime.UtcNow));

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(1, backend.CheckpointsDeleted.Count);
    }

    [TestMethod]
    public async Task DeleteCheckpoint_WithWrongKey_FailsWithInvalidArgument()
    {
        StubBackend backend = new();
        ResearchLabService service = new(settings, backend);
        Lab lab = await ProvisionLab(service, backend);
        LabCheckpoint ckpt = (await service.CreateCheckpointAsync(lab.LabId, "pre")).Data!;

        ApiResponse result = await service.DeleteCheckpointAsync(
            lab.LabId, ckpt.Id, new LabConfirmation("destroy", DateTime.UtcNow));

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.InvalidArgument, result.ErrorKind);
        Assert.AreEqual(0, backend.CheckpointsDeleted.Count);
    }

    private async Task<Lab> ProvisionLab(ResearchLabService service, StubBackend backend)
    {
        _ = backend;
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: "C:\\fake.vhdx")).Data!;
        ApiResponse<Lab> provisioned = await service.CreateAsync(planned.LabId);
        Assert.IsTrue(provisioned.Success, provisioned.Error);
        return provisioned.Data!;
    }

    private static ResolvedProfile BuildResolved(string id = "windows-binary-triage")
    {
        string mode = id.EndsWith("-networked", StringComparison.Ordinal) ? "networked" : "offline";
        return BuildResolvedWithMode(id, mode);
    }

    private static ResolvedProfile BuildResolvedWithMode(string id, string mode)
    {
        Profile profile = new()
        {
            SchemaVersion = "0.1.0",
            Id = id,
            Revision = 1,
            Name = "Lab Fixture",
            OsFamily = "windows",
            Isolation = new ProfileIsolation
            {
                Mode = mode,
                ScopeRequired = string.Equals(mode, "networked", StringComparison.Ordinal),
            },
            BaseImage = new ProfileBaseImage
            {
                Id = "img-x",
                Version = "1.0.0",
                Sha256 = new string('0', 64),
            },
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
        return new ResolvedProfile(profile, Sha256: new string('a', 64), ExtendsChain: [id]);
    }

    private sealed class StubBackend : ILabHyperVBackend
    {
        public Task<ApiResponse> VerifyOwnershipAsync(Lab lab, bool allowMissing, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse.Ok());

        public List<string> DisksCreated { get; } = [];
        public List<string> DisksDeleted { get; } = [];
        public List<string> VmsCreated { get; } = [];
        public List<Guid> VmsStarted { get; } = [];
        public List<Guid> VmsStopped { get; } = [];
        public List<Guid> VmsDestroyed { get; } = [];

        public bool FailOnDiskCreate { get; init; }
        public bool FailOnVmCreate { get; init; }

        public Task<ApiResponse> CreateDifferencingDiskAsync(string baseImagePath, string diffDiskPath, CancellationToken cancellationToken = default)
        {
            if (FailOnDiskCreate) return Task.FromResult(ApiResponse.Fail("stub: disk create refused"));
            DisksCreated.Add(diffDiskPath);
            return Task.FromResult(ApiResponse.Ok());
        }

        public Task<ApiResponse<LabResourceBinding>> CreateVmAsync(string vmName, string diffDiskPath, int vcpu, int memoryMiB, string? switchId, CancellationToken cancellationToken = default)
        {
            if (FailOnVmCreate) return Task.FromResult(ApiResponse<LabResourceBinding>.Fail("stub: vm create refused"));
            VmsCreated.Add(vmName);
            return Task.FromResult(ApiResponse<LabResourceBinding>.Ok(new(Guid.NewGuid(), "fixture-disk")));
        }

        public Task<ApiResponse> StartVmAsync(Guid vmId, CancellationToken cancellationToken = default)
        {
            VmsStarted.Add(vmId);
            return Task.FromResult(ApiResponse.Ok());
        }

        public Task<ApiResponse> StopVmAsync(Guid vmId, CancellationToken cancellationToken = default)
        {
            VmsStopped.Add(vmId);
            return Task.FromResult(ApiResponse.Ok());
        }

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

        public List<(Guid Vm, string Name, LabCheckpointKind Kind)> CheckpointsCreated { get; } = [];
        public List<(Guid Vm, Guid Id)> CheckpointsRestored { get; } = [];
        public List<(Guid Vm, Guid Id)> CheckpointsDeleted { get; } = [];
        public Dictionary<Guid, List<BackendCheckpoint>> CheckpointsByVm { get; } = new();
        public bool FailOnCheckpointCreate { get; init; }

        public Task<ApiResponse<Guid>> CreateCheckpointAsync(Guid vmId, string checkpointName,
            LabCheckpointKind kind, CancellationToken cancellationToken = default)
        {
            if (FailOnCheckpointCreate) return Task.FromResult(ApiResponse<Guid>.Fail("stub: checkpoint create refused"));
            var id = Guid.NewGuid();
            CheckpointsCreated.Add((vmId, checkpointName, kind));
            if (!CheckpointsByVm.TryGetValue(vmId, out var list)) CheckpointsByVm[vmId] = list = [];
            list.Add(new BackendCheckpoint(id, checkpointName, DateTimeOffset.UtcNow, ParentId: null, kind));
            return Task.FromResult(ApiResponse<Guid>.Ok(id));
        }

        public Task<ApiResponse<IReadOnlyList<BackendCheckpoint>>> ListCheckpointsAsync(Guid vmId,
            CancellationToken cancellationToken = default)
        {
            if (!CheckpointsByVm.TryGetValue(vmId, out var list)) list = [];
            IReadOnlyList<BackendCheckpoint> readOnly = [.. list];
            return Task.FromResult(ApiResponse<IReadOnlyList<BackendCheckpoint>>.Ok(readOnly));
        }

        public Task<ApiResponse> RestoreCheckpointAsync(Guid vmId, Guid checkpointId,
            CancellationToken cancellationToken = default)
        {
            CheckpointsRestored.Add((vmId, checkpointId));
            return Task.FromResult(ApiResponse.Ok());
        }

        public Task<ApiResponse> DeleteCheckpointAsync(Guid vmId, Guid checkpointId,
            CancellationToken cancellationToken = default)
        {
            CheckpointsDeleted.Add((vmId, checkpointId));
            if (CheckpointsByVm.TryGetValue(vmId, out var list))
                list.RemoveAll(c => c.Id == checkpointId);
            return Task.FromResult(ApiResponse.Ok());
        }
    }
}
