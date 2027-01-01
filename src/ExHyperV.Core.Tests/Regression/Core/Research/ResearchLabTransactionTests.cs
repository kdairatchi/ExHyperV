using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// R-09: Per-lab transaction + checkpoint-cap reservation.
///
/// These tests pin the concurrency contract on every mutating lab
/// operation. Each lab holds a process-local per-lab semaphore keyed by
/// its canonical owned workspace; the semaphore gates the full
/// read → policy-check → backend-call → write cycle so two concurrent
/// callers cannot both see <c>count &lt; cap</c> or both claim the same
/// checkpoint name.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ResearchLabTransactionTests
{
    private string workspaceRoot = string.Empty;
    private ResearchSettings settings = ResearchSettings.Default;
    private string baseImagePath = string.Empty;
    private static readonly DateTimeOffset MeasurementTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [TestInitialize]
    public void CreateIsolatedWorkspace()
    {
        workspaceRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-R09", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspaceRoot);
        baseImagePath = Path.Combine(workspaceRoot, "base.vhdx");
        File.WriteAllText(baseImagePath, "R-09 base image fixture");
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

    /// <summary>
    /// Fires N parallel <c>CreateCheckpointAsync</c> calls when the lab
    /// holds <c>cap - 1</c> checkpoints. Exactly one must succeed; the
    /// rest must refuse with <c>lab.checkpoint.limitReached</c>. The
    /// race window exists because the current code reads the list, checks
    /// <c>count &lt; cap</c>, then calls the backend — without a lock
    /// every caller sees the same pre-create count.
    /// </summary>
    [TestMethod]
    public async Task TwoCreateCheckpoint_AtCapMinusOne_OnlyOneSucceeds()
    {
        settings = settings with { Limits = settings.Limits with { MaxCheckpointsPerLab = 2 } };
        GatedBackend backend = new();
        ResearchLabService service = CreateService(backend);
        Lab lab = await ProvisionLab(service, backend);
        Assert.IsTrue((await service.CreateCheckpointAsync(lab.LabId, "seed")).Success, "fixture setup");

        // Gate the backend so the two parallel CreateCheckpoint calls
        // both reach the cap check before either commits. Without the
        // lock they both observe count == 1 and both proceed. With the
        // lock the second caller waits until the first releases, reads
        // count == 2, and refuses.
        backend.GateCreateCheckpoint = true;
        Task<ApiResponse<LabCheckpoint>> a = service.CreateCheckpointAsync(lab.LabId, "parallel-a");
        Task<ApiResponse<LabCheckpoint>> b = service.CreateCheckpointAsync(lab.LabId, "parallel-b");
        await backend.WaitForBackendArrivals(1);
        backend.GateCreateCheckpoint = false;
        backend.ReleaseBackendGate();
        ApiResponse<LabCheckpoint>[] results = await Task.WhenAll(a, b);

        int successes = results.Count(r => r.Success);
        int capFailures = results.Count(r => !r.Success && (r.Error ?? "").Contains("lab.checkpoint.limitReached"));
        Assert.AreEqual(1, successes, "Exactly one parallel CreateCheckpoint must admit when count starts at cap - 1.");
        Assert.AreEqual(1, capFailures, "The other parallel CreateCheckpoint must refuse with lab.checkpoint.limitReached.");
        Assert.AreEqual(2, backend.CheckpointsCreated.Count, "Backend must see exactly two total create calls (seed + one admitted).");
    }

    /// <summary>
    /// Two parallel <c>CreateCheckpointAsync</c> calls with the same
    /// name: exactly one wins; the other refuses with
    /// <c>lab.checkpoint.nameConflict</c>. Without a lock both callers
    /// see an empty list and both admit. With the lock the second
    /// caller re-reads the list and sees the first entry.
    /// </summary>
    [TestMethod]
    public async Task TwoCreateCheckpoint_SameName_OnlyOneSucceeds()
    {
        settings = settings with { Limits = settings.Limits with { MaxCheckpointsPerLab = 4 } };
        GatedBackend backend = new();
        ResearchLabService service = CreateService(backend);
        Lab lab = await ProvisionLab(service, backend);

        backend.GateCreateCheckpoint = true;
        Task<ApiResponse<LabCheckpoint>> a = service.CreateCheckpointAsync(lab.LabId, "same-name");
        Task<ApiResponse<LabCheckpoint>> b = service.CreateCheckpointAsync(lab.LabId, "same-name");
        await backend.WaitForBackendArrivals(1);
        backend.GateCreateCheckpoint = false;
        backend.ReleaseBackendGate();
        ApiResponse<LabCheckpoint>[] results = await Task.WhenAll(a, b);

        int successes = results.Count(r => r.Success);
        int conflicts = results.Count(r => !r.Success && (r.Error ?? "").Contains("lab.checkpoint.nameConflict"));
        Assert.AreEqual(1, successes, "Exactly one parallel CreateCheckpoint with the same name must admit.");
        Assert.AreEqual(1, conflicts, "The other must refuse with lab.checkpoint.nameConflict.");
    }

    /// <summary>
    /// State-transition linearisation: two parallel <c>StartAsync</c>
    /// calls on the same Provisioned lab. Start requires Provisioned
    /// or Stopped; it does NOT accept Running. Without the lock both
    /// callers read <c>Provisioned</c> at the same time, both call
    /// <c>StartVm</c>, and both write <c>Running</c> — the state-
    /// transition guard is checked on a stale read. With the lock the
    /// second caller re-reads <c>Running</c> inside the critical
    /// section and refuses with <c>lab.start.wrongState</c>. This
    /// deterministic pair stands in for the R-09 spec's named
    /// "StartAndDestroy" pair, which is not deterministic because
    /// DestroyAsync accepts any non-Destroyed state by design.
    /// </summary>
    [TestMethod]
    public async Task StartAndStart_Overlap_OneWins_OtherRejectedByWrongState()
    {
        GatedBackend backend = new();
        ResearchLabService service = CreateService(backend);
        Lab lab = await ProvisionLab(service, backend);

        backend.GateStart = true;
        Task<ApiResponse<Lab>> starterA = service.StartAsync(lab.LabId);
        Task<ApiResponse<Lab>> starterB = service.StartAsync(lab.LabId);
        await backend.WaitForBackendArrivals(1);
        backend.GateStart = false;
        backend.ReleaseBackendGate();
        ApiResponse<Lab>[] results = await Task.WhenAll(starterA, starterB);

        int successes = results.Count(r => r.Success);
        int wrongState = results.Count(r => !r.Success
            && r.ErrorKind == ApiErrorKind.InvalidState
            && (r.Error ?? "").Contains("lab.start.wrongState"));
        Assert.AreEqual(1, successes, $"Exactly one parallel Start must succeed. Got: {results[0].Error} | {results[1].Error}");
        Assert.AreEqual(1, wrongState, "The loser must re-read Running inside the lock and refuse with lab.start.wrongState.");
    }

    /// <summary>
    /// Negative control: sequential cap is already enforced without
    /// concurrency. This test pins that the lock addition does not
    /// regress the sequential case — the existing behaviour is retained.
    /// </summary>
    [TestMethod]
    public async Task SingleThreadedCapCase_StillRefuses()
    {
        settings = settings with { Limits = settings.Limits with { MaxCheckpointsPerLab = 1 } };
        GatedBackend backend = new();
        ResearchLabService service = CreateService(backend);
        Lab lab = await ProvisionLab(service, backend);

        Assert.IsTrue((await service.CreateCheckpointAsync(lab.LabId, "only")).Success);

        ApiResponse<LabCheckpoint> blocked = await service.CreateCheckpointAsync(lab.LabId, "over-cap");
        Assert.IsFalse(blocked.Success, "Sequential cap must still refuse.");
        StringAssert.Contains(blocked.Error!, "lab.checkpoint.limitReached");
    }

    /// <summary>
    /// A backend throw inside the critical section must release the
    /// lock. The next operation on the same lab must acquire the lock
    /// within the normal timeout — a leaked semaphore would hang or
    /// time out.
    /// </summary>
    [TestMethod]
    public async Task LabLock_NotLeaked_OnBackendFailure()
    {
        GatedBackend backend = new();
        ResearchLabService service = CreateService(backend);
        Lab lab = await ProvisionLab(service, backend);

        // Force the backend to throw inside CreateCheckpointAsync.
        backend.ThrowOnNextCreateCheckpoint = true;
        try
        {
            await service.CreateCheckpointAsync(lab.LabId, "boom");
            // Some services wrap the throw into a Fail; either way the
            // lock must release.
        }
        catch (InvalidOperationException) { /* expected */ }

        // The next op must succeed within the default timeout. If the
        // lock had been leaked this call would either hang or return
        // lab.lock.timeout / run.transaction.timeout. Success here
        // proves the lock was released.
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(5));
        ApiResponse<LabCheckpoint> nextOp = await service.CreateCheckpointAsync(lab.LabId, "after-failure", cancellationToken: cts.Token);
        Assert.IsTrue(nextOp.Success, nextOp.Error);
    }

    private ResearchLabService CreateService(GatedBackend backend) =>
        new(settings, backend, ResearchPathProbe.Instance,
            new LabPreflightGate(new FixedClock(),
                (request, _) => Task.FromResult<LabHostFacts?>(new LabHostFacts(
                    request, Environment.MachineName, MeasurementTime,
                    new HostCapabilities(true, false, 4500, 41L * 1024 * 1024 * 1024)))));

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => MeasurementTime;
    }

    private async Task<Lab> ProvisionLab(ResearchLabService service, GatedBackend backend)
    {
        _ = backend;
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
            Id = "r09-fixture",
            Revision = 1,
            Name = "R-09 Fixture",
            OsFamily = "windows",
            Isolation = new ProfileIsolation { Mode = "offline", ScopeRequired = false },
            BaseImage = new ProfileBaseImage { Id = "img-x", Version = "1.0.0", Sha256 = new string('0', 64) },
            Resources = new ProfileResources { Vcpu = 2, MemoryMiB = 4096, DiskGiB = 40 },
            Integration = new ProfileIntegration
            {
                Clipboard = false, Usb = false, HostMounts = [], Passthrough = [], EnhancedSession = false,
            },
            Confirmations = ["destroy"],
            Tools = [new ProfileTool { Adapter = "noop", Version = "1.0.0", Side = "host" }],
            Steps = [new ProfileStep { Id = "s1", Type = "preflight" }],
            Evidence = new ProfileEvidence { RetentionDays = 30 },
        };
        return new ResolvedProfile(profile, Sha256: new string('a', 64), ExtendsChain: ["r09-fixture"]);
    }

    /// <summary>
    /// Backend with per-method gates so tests can pause the backend
    /// mid-call and observe concurrent caller behaviour. The
    /// <c>ReleaseBackendGate</c> call releases all waiters at once so
    /// the race window inside the service is as wide as possible.
    /// </summary>
    private sealed class GatedBackend : ILabHyperVBackend
    {
        public bool GateCreateCheckpoint;
        public bool GateStart;
        public bool ThrowOnNextCreateCheckpoint;

        private readonly SemaphoreSlim arrivalSignal = new(0);
        private readonly ManualResetEventSlim releaseGate = new(false);
        public int BackendArrivals;

        public List<(Guid Vm, string Name, LabCheckpointKind Kind)> CheckpointsCreated { get; } = [];
        public Dictionary<Guid, List<BackendCheckpoint>> CheckpointsByVm { get; } = new();

        public async Task WaitForBackendArrivals(int n, int timeoutMs = 5000)
        {
            for (int i = 0; i < n; i++)
            {
                if (!await arrivalSignal.WaitAsync(timeoutMs))
                    throw new TimeoutException($"Only {i}/{n} backend arrivals observed within {timeoutMs}ms.");
            }
        }

        public void ReleaseBackendGate() => releaseGate.Set();

        public Task<ApiResponse> VerifyOwnershipAsync(Lab lab, bool allowMissing, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse.Ok());

        public Task<ApiResponse> CreateDifferencingDiskAsync(string baseImagePath, string diffDiskPath, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse.Ok());

        public Task<ApiResponse<LabResourceBinding>> CreateVmAsync(string vmName, string diffDiskPath, int vcpu, int memoryMiB, string? switchId, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse<LabResourceBinding>.Ok(new LabResourceBinding(Guid.NewGuid(), "fixture-disk")));

        public Task<ApiResponse> StartVmAsync(Guid vmId, CancellationToken cancellationToken = default)
            => Gated(GateStart);

        public Task<ApiResponse> StopVmAsync(Guid vmId, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse.Ok());

        public Task<ApiResponse> DestroyVmAsync(Guid vmId, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse.Ok());

        public Task<ApiResponse> DeleteDiskAsync(string diskPath, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse.Ok());

        public async Task<ApiResponse<Guid>> CreateCheckpointAsync(Guid vmId, string checkpointName, LabCheckpointKind kind,
            CancellationToken cancellationToken = default)
        {
            if (ThrowOnNextCreateCheckpoint)
            {
                ThrowOnNextCreateCheckpoint = false;
                throw new InvalidOperationException("backend throw inside critical section");
            }
            await EnterGate(GateCreateCheckpoint).ConfigureAwait(false);
            Guid id = Guid.NewGuid();
            lock (CheckpointsCreated)
            {
                CheckpointsCreated.Add((vmId, checkpointName, kind));
                if (!CheckpointsByVm.TryGetValue(vmId, out var list)) CheckpointsByVm[vmId] = list = [];
                list.Add(new BackendCheckpoint(id, checkpointName, DateTimeOffset.UtcNow, ParentId: null, kind));
            }
            return ApiResponse<Guid>.Ok(id);
        }

        public Task<ApiResponse<IReadOnlyList<BackendCheckpoint>>> ListCheckpointsAsync(Guid vmId, CancellationToken cancellationToken = default)
        {
            lock (CheckpointsCreated)
            {
                if (!CheckpointsByVm.TryGetValue(vmId, out var list)) list = [];
                IReadOnlyList<BackendCheckpoint> readOnly = [.. list];
                return Task.FromResult(ApiResponse<IReadOnlyList<BackendCheckpoint>>.Ok(readOnly));
            }
        }

        public Task<ApiResponse> RestoreCheckpointAsync(Guid vmId, Guid checkpointId, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse.Ok());

        public Task<ApiResponse> DeleteCheckpointAsync(Guid vmId, Guid checkpointId, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse.Ok());

        private async Task<ApiResponse> Gated(bool gate)
        {
            await EnterGate(gate).ConfigureAwait(false);
            return ApiResponse.Ok();
        }

        private Task EnterGate(bool gate)
        {
            if (!gate) return Task.CompletedTask;
            Interlocked.Increment(ref BackendArrivals);
            arrivalSignal.Release();
            return Task.Run(() => releaseGate.Wait());
        }
    }
}
