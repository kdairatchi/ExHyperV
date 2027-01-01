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
    /// rest must refuse with <c>lab.checkpoint.capReached</c>. The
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
        int capFailures = results.Count(r => !r.Success && (r.Error ?? "").Contains("lab.checkpoint.capReached"));
        Assert.AreEqual(1, successes, "Exactly one parallel CreateCheckpoint must admit when count starts at cap - 1.");
        Assert.AreEqual(1, capFailures, "The other parallel CreateCheckpoint must refuse with lab.checkpoint.capReached.");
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
        StringAssert.Contains(blocked.Error!, "lab.checkpoint.capReached");
    }

    /// <summary>
    /// A backend throw inside the critical section must release the
    /// lock. The next operation on the same lab must acquire the lock
    /// within the normal timeout — a leaked semaphore would hang or
    /// time out. ORACLE R-09 P1: assert the injected exception actually
    /// reached this test (the backend's sentinel was thrown) so the
    /// fixture stays honest if the backend's throw site is renamed.
    /// </summary>
    [TestMethod]
    public async Task LabLock_NotLeaked_OnBackendFailure()
    {
        GatedBackend backend = new();
        ResearchLabService service = CreateService(backend);
        Lab lab = await ProvisionLab(service, backend);

        // Force the backend to throw inside CreateCheckpointAsync.
        backend.ThrowOnNextCreateCheckpoint = true;
        bool injectedThrow = false;
        try
        {
            await service.CreateCheckpointAsync(lab.LabId, "boom");
            // Some services wrap the throw into a Fail; either way the
            // lock must release.
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("backend throw inside critical section"))
        {
            injectedThrow = true;
        }
        Assert.IsTrue(injectedThrow,
            "The injected backend exception must have been observed — guard against the service silently swallowing throws from the critical section.");

        // The next op must succeed within the default timeout. If the
        // lock had been leaked this call would either hang or return
        // lab.lock.timeout / run.transaction.timeout. Success here
        // proves the lock was released.
        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(5));
        ApiResponse<LabCheckpoint> nextOp = await service.CreateCheckpointAsync(lab.LabId, "after-failure", cancellationToken: cts.Token);
        Assert.IsTrue(nextOp.Success, nextOp.Error);
    }

    /// <summary>
    /// ORACLE R-09 P1: cross-operation linearisation with a proper
    /// state-teardown interaction. Destroy acquires the lock first and
    /// runs to completion (lab → Destroyed). A queued Start request must
    /// wait for the lock, then re-read the manifest inside the critical
    /// section and refuse with <c>lab.start.wrongState</c>. This is the
    /// guarantee the R-09 spec named <c>StartAndDestroy_Overlap_...</c>
    /// — the destroy-first variant is deterministic because Destroy
    /// accepts any non-Destroyed state, so ordering is enforced rather
    /// than raced.
    /// </summary>
    [TestMethod]
    public async Task DestroyThenQueuedStart_StartWaitsForLease_ThenRejectsDestroyedState()
    {
        GatedBackend backend = new();
        ResearchLabService service = CreateService(backend);
        Lab lab = await ProvisionLab(service, backend);

        LabConfirmation destroyConfirmation = new("destroy", DateTime.UtcNow);
        // Gate destroy's backend call so Start can queue behind the lock.
        backend.GateDestroy = true;
        Task<ApiResponse<Lab>> destroyTask = service.DestroyAsync(lab.LabId, destroyConfirmation);
        await backend.WaitForBackendArrivals(1);

        // Start is now queued — the lock is held by Destroy.
        Task<ApiResponse<Lab>> startTask = service.StartAsync(lab.LabId);

        // Release Destroy so it completes, freeing the lock. Start then
        // acquires it, re-reads Destroyed, and refuses.
        backend.GateDestroy = false;
        backend.ReleaseBackendGate();

        ApiResponse<Lab> destroyResult = await destroyTask;
        Assert.IsTrue(destroyResult.Success, destroyResult.Error);

        ApiResponse<Lab> startResult = await startTask;
        Assert.IsFalse(startResult.Success,
            "Start must not succeed after Destroy — the lab no longer exists.");
        Assert.IsTrue(
            (startResult.Error ?? "").Contains("lab.start.wrongState") ||
            (startResult.Error ?? "").Contains("lab.not.found") ||
            (startResult.Error ?? "").Contains("Destroyed"),
            $"Expected a state or not-found refusal after Destroy; got: {startResult.Error}");
    }

    /// <summary>
    /// ORACLE R-09 P1: a queued operation whose cancellation token fires
    /// while it is waiting for the lab lease must surface OCE, not a
    /// spurious success or a silent timeout. Distinguishing cancellation
    /// from timeout matters because callers act differently on each.
    /// </summary>
    [TestMethod]
    public async Task QueuedOperation_Cancellation_SurfacesOperationCanceled()
    {
        GatedBackend backend = new();
        ResearchLabService service = CreateService(backend);
        Lab lab = await ProvisionLab(service, backend);

        // Hold the lease indefinitely via a gated CreateCheckpoint.
        backend.GateCreateCheckpoint = true;
        Task<ApiResponse<LabCheckpoint>> holder = service.CreateCheckpointAsync(lab.LabId, "holder");
        await backend.WaitForBackendArrivals(1);

        using CancellationTokenSource cts = new();
        Task<ApiResponse<LabCheckpoint>> queued = service.CreateCheckpointAsync(lab.LabId, "queued", cancellationToken: cts.Token);
        cts.CancelAfter(TimeSpan.FromMilliseconds(100));

        try
        {
            ApiResponse<LabCheckpoint> result = await queued;
            Assert.Fail($"Cancelling the queued call must surface OperationCanceledException, got result: Success={result.Success}, Error={result.Error}");
        }
        catch (OperationCanceledException)
        {
            // expected
        }

        // Release the holder so the test's cleanup does not hang.
        backend.GateCreateCheckpoint = false;
        backend.ReleaseBackendGate();
        await holder;
    }

    /// <summary>
    /// ORACLE R-09 P1: a queued operation that cannot acquire the lease
    /// within <c>mutationTimeout</c> must surface <c>lab.lock.timeout</c>
    /// with the <see cref="CoreErrorCode.OperationTimedOut"/> diagnostic.
    /// The assertion uses a very short service-level mutation timeout so
    /// the test remains fast without racing the OS scheduler.
    /// </summary>
    [TestMethod]
    public async Task QueuedOperation_Timeout_SurfacesLabLockTimeout()
    {
        GatedBackend backend = new();
        // Service with an aggressively short mutation timeout so the
        // queued call gives up before the holder releases.
        ResearchLabService service = new(settings, backend, ResearchPathProbe.Instance,
            new LabPreflightGate(new FixedClock(),
                (request, _) => Task.FromResult<LabHostFacts?>(new LabHostFacts(
                    request, Environment.MachineName, MeasurementTime,
                    new HostCapabilities(true, false, 4500, 41L * 1024 * 1024 * 1024)))),
            mutationTimeout: TimeSpan.FromMilliseconds(200));
        Lab lab = await ProvisionLab(service, backend);

        backend.GateCreateCheckpoint = true;
        Task<ApiResponse<LabCheckpoint>> holder = service.CreateCheckpointAsync(lab.LabId, "holder");
        await backend.WaitForBackendArrivals(1);

        ApiResponse<LabCheckpoint> timedOut = await service.CreateCheckpointAsync(lab.LabId, "timed-out");
        Assert.IsFalse(timedOut.Success, "A queued call that exceeds mutationTimeout must fail, not succeed.");
        StringAssert.Contains(timedOut.Error!, "lab.lock.timeout");
        Assert.AreEqual(CoreErrorCode.OperationTimedOut, timedOut.DiagnosticCode,
            "Timeout must carry the CoreErrorCode.OperationTimedOut diagnostic so callers can distinguish it from cancellation.");

        // Release the holder so its task completes cleanly.
        backend.GateCreateCheckpoint = false;
        backend.ReleaseBackendGate();
        await holder;
    }

    /// <summary>
    /// ORACLE R-09 P0: after an OutcomeUnknown create, the reservation
    /// is retained against the cap until an explicit reconcile observes
    /// it. The next CreateCheckpoint on the same lab must refuse when
    /// the reserved count plus live count meets the cap — even though
    /// Hyper-V's own list shows a value that alone would pass the cap
    /// check.
    /// </summary>
    [TestMethod]
    public async Task CheckpointReservation_OnOutcomeUnknown_BlocksNextCreate_UntilReconciled()
    {
        settings = settings with { Limits = settings.Limits with { MaxCheckpointsPerLab = 1 } };
        GatedBackend backend = new();
        ResearchLabService service = CreateService(backend);
        Lab lab = await ProvisionLab(service, backend);

        // First CreateCheckpoint returns OutcomeUnknown *without* the
        // checkpoint appearing in the backend's list — this is the
        // in-flight-unknown case.
        backend.ReturnOutcomeUnknownOnNextCreateCheckpoint = true;
        ApiResponse<LabCheckpoint> first = await service.CreateCheckpointAsync(lab.LabId, "unknown");
        Assert.IsFalse(first.Success, "The first call must surface the OutcomeUnknown failure to the caller.");
        Assert.AreEqual(ApiErrorKind.OutcomeUnknown, first.ErrorKind);
        Assert.AreEqual(0, backend.CheckpointsByVm.Values.Sum(l => l.Count),
            "Fixture: OutcomeUnknown leaves the backend list unchanged.");

        // The cap is 1. A naive service would see list.Count == 0 and
        // admit. With the reservation retained against the cap, the
        // second call must refuse — the phantom checkpoint might still
        // exist in Hyper-V and slip past the cap.
        ApiResponse<LabCheckpoint> second = await service.CreateCheckpointAsync(lab.LabId, "after-unknown");
        Assert.IsFalse(second.Success,
            "A follow-up create after an OutcomeUnknown submission must be refused — the reservation stays outstanding against the cap.");
        StringAssert.Contains(second.Error!, "lab.checkpoint.capReached");
        Assert.AreEqual(ApiErrorKind.InvalidState, second.ErrorKind);
    }

    /// <summary>
    /// ORACLE R-09 closure: OutcomeUnknown must not be silently swapped
    /// to success because the target name happens to appear in the
    /// backend's list afterwards. An unrelated process (or a prior
    /// operation) may have placed that name. The service must surface
    /// the OutcomeUnknown outcome and retain the reservation.
    /// </summary>
    [TestMethod]
    public async Task OutcomeUnknownCreate_DoesNotSwapToSuccessByLateNameMatch()
    {
        settings = settings with { Limits = settings.Limits with { MaxCheckpointsPerLab = 5 } };
        GatedBackend backend = new();
        ResearchLabService service = CreateService(backend);
        Lab lab = await ProvisionLab(service, backend);

        // The backend returns OutcomeUnknown AND injects an unrelated
        // same-named checkpoint into its list just before returning, so
        // any name-match reconcile in the service would wrongly return
        // that phantom as our success.
        backend.ReturnOutcomeUnknownOnNextCreateCheckpoint = true;
        backend.InjectUnrelatedOnOutcomeUnknown = true;

        ApiResponse<LabCheckpoint> result = await service.CreateCheckpointAsync(lab.LabId, "race-name");

        Assert.IsFalse(result.Success,
            "OutcomeUnknown must not be swapped to success by name match — an unrelated arrival could have taken that name.");
        Assert.AreEqual(ApiErrorKind.OutcomeUnknown, result.ErrorKind,
            "The surface to the caller must remain OutcomeUnknown; the reservation is an internal guard.");
    }

    /// <summary>
    /// ORACLE R-09 closure: reservations accumulate per operation, not
    /// as a bulk count. Two sequential OutcomeUnknown submissions at
    /// <c>cap=2</c> consume both slots; the third must refuse even
    /// though Hyper-V's list is empty.
    /// </summary>
    [TestMethod]
    public async Task TwoOutcomeUnknowns_AccumulateReservationsAgainstCap()
    {
        settings = settings with { Limits = settings.Limits with { MaxCheckpointsPerLab = 2 } };
        GatedBackend backend = new();
        ResearchLabService service = CreateService(backend);
        Lab lab = await ProvisionLab(service, backend);

        backend.ReturnOutcomeUnknownOnNextCreateCheckpoint = true;
        ApiResponse<LabCheckpoint> a = await service.CreateCheckpointAsync(lab.LabId, "unknown-a");
        Assert.AreEqual(ApiErrorKind.OutcomeUnknown, a.ErrorKind, "Fixture: first call surfaces OutcomeUnknown.");

        backend.ReturnOutcomeUnknownOnNextCreateCheckpoint = true;
        ApiResponse<LabCheckpoint> b = await service.CreateCheckpointAsync(lab.LabId, "unknown-b");
        Assert.AreEqual(ApiErrorKind.OutcomeUnknown, b.ErrorKind,
            "Second submission must still admit to the backend (cap=2, reservations=1, live=0) before surfacing OutcomeUnknown.");

        ApiResponse<LabCheckpoint> third = await service.CreateCheckpointAsync(lab.LabId, "after-two");
        Assert.IsFalse(third.Success,
            "With two outstanding reservations at cap=2, the third create must refuse — each operation is tracked separately.");
        StringAssert.Contains(third.Error!, "lab.checkpoint.capReached");
        Assert.AreEqual(ApiErrorKind.InvalidState, third.ErrorKind);
    }

    /// <summary>
    /// ORACLE R-09 closure: a backend throw while submitting a checkpoint
    /// is the reconciliation-failure case. Submission outcome is
    /// ambiguous, so the reservation established just before submission
    /// must survive, and the next create at cap must refuse.
    /// </summary>
    [TestMethod]
    public async Task CreateCheckpoint_BackendThrow_PreservesReservation()
    {
        settings = settings with { Limits = settings.Limits with { MaxCheckpointsPerLab = 1 } };
        GatedBackend backend = new();
        ResearchLabService service = CreateService(backend);
        Lab lab = await ProvisionLab(service, backend);

        backend.ThrowOnNextCreateCheckpoint = true;
        bool threw = false;
        try { await service.CreateCheckpointAsync(lab.LabId, "thrown"); }
        catch (InvalidOperationException ex) when (ex.Message.Contains("backend throw inside critical section"))
        {
            threw = true;
        }
        Assert.IsTrue(threw, "Backend throw must propagate through the service.");

        // Reservation established before backend.CreateCheckpointAsync is
        // retained on throw; the next create at cap=1 must refuse.
        ApiResponse<LabCheckpoint> second = await service.CreateCheckpointAsync(lab.LabId, "after-throw");
        Assert.IsFalse(second.Success,
            "Backend throw leaves submission outcome ambiguous; reservation retained; next create refused at cap.");
        StringAssert.Contains(second.Error!, "lab.checkpoint.capReached");
    }

    /// <summary>
    /// ORACLE R-09 closure: restart behavior is explicit and documented.
    /// Reservations are process-local. A new service instance built
    /// against the same backend state has no memory of prior
    /// submissions — the new cap check is live-count only. This test
    /// pins the contract so future callers see the documented boundary.
    ///
    /// Bounded design note: durable reservation state would require a
    /// file-backed ledger colocated with the lab manifest. That is not
    /// in scope for this closure; within a live service instance, the
    /// cap is conservatively closed. Operator-visible recovery is a
    /// service restart (which intentionally re-opens capacity).
    /// </summary>
    [TestMethod]
    public async Task ServiceReinstantiation_ForgetsReservations_ByDesign()
    {
        settings = settings with { Limits = settings.Limits with { MaxCheckpointsPerLab = 1 } };
        GatedBackend backend = new();
        ResearchLabService first = CreateService(backend);
        Lab lab = await ProvisionLab(first, backend);

        backend.ReturnOutcomeUnknownOnNextCreateCheckpoint = true;
        ApiResponse<LabCheckpoint> outcomeUnknown = await first.CreateCheckpointAsync(lab.LabId, "unknown");
        Assert.AreEqual(ApiErrorKind.OutcomeUnknown, outcomeUnknown.ErrorKind);

        // Same service refuses — reservation retained.
        ApiResponse<LabCheckpoint> blocked = await first.CreateCheckpointAsync(lab.LabId, "after");
        Assert.IsFalse(blocked.Success, "Pre-restart: reservation blocks new creates.");
        StringAssert.Contains(blocked.Error!, "lab.checkpoint.capReached");

        // Re-instantiate the service against the same settings + backend.
        // Reservations are process-local; the new instance starts with an
        // empty reservation ledger. The documented trade is capacity
        // re-opens after restart.
        ResearchLabService second = CreateService(backend);
        ApiResponse<LabCheckpoint> admittedAfterRestart = await second.CreateCheckpointAsync(lab.LabId, "after-restart");
        Assert.IsTrue(admittedAfterRestart.Success,
            $"After re-instantiation the reservation is gone by design — live-only cap check admits. Got: {admittedAfterRestart.Error}");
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
        public bool GateDestroy;
        public bool ThrowOnNextCreateCheckpoint;
        public bool ReturnOutcomeUnknownOnNextCreateCheckpoint;

        /// <summary>
        /// ORACLE R-09 closure: when the next create returns OutcomeUnknown,
        /// inject an unrelated same-named checkpoint into the backend's list
        /// just before returning. Any name-match reconciliation in the
        /// service would then wrongly attribute the unrelated arrival to
        /// the failed submission.
        /// </summary>
        public bool InjectUnrelatedOnOutcomeUnknown;

        /// <summary>
        /// ORACLE R-09 closure: next ListCheckpointsAsync call throws. Used
        /// to prove that a reconcile failure after OutcomeUnknown does not
        /// silently release the reservation.
        /// </summary>
        public bool ThrowOnNextListCheckpoints;

        private readonly SemaphoreSlim arrivalSignal = new(0);
        private readonly ManualResetEventSlim releaseGate = new(false);
        public int BackendArrivals;

        public Guid? LastVmCreated { get; private set; }

        public List<(Guid Vm, string Name, LabCheckpointKind Kind)> CheckpointsCreated { get; } = [];
        public Dictionary<Guid, List<BackendCheckpoint>> CheckpointsByVm { get; } = new();

        /// <summary>
        /// Direct backend mutation that does not go through the service —
        /// models an external caller (manual Hyper-V PowerShell, another
        /// automation) adding a checkpoint this service never submitted.
        /// </summary>
        public void InjectCheckpointDirectly(string name)
        {
            if (LastVmCreated is not { } vmId)
                throw new InvalidOperationException("InjectCheckpointDirectly: no VM has been created on this backend.");
            lock (CheckpointsCreated)
            {
                if (!CheckpointsByVm.TryGetValue(vmId, out var list)) CheckpointsByVm[vmId] = list = [];
                list.Add(new BackendCheckpoint(Guid.NewGuid(), name, DateTimeOffset.UtcNow, ParentId: null, LabCheckpointKind.Standard));
            }
        }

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
        {
            Guid id = Guid.NewGuid();
            LastVmCreated = id;
            return Task.FromResult(ApiResponse<LabResourceBinding>.Ok(new LabResourceBinding(id, "fixture-disk")));
        }

        public Task<ApiResponse> StartVmAsync(Guid vmId, CancellationToken cancellationToken = default)
            => Gated(GateStart);

        public Task<ApiResponse> StopVmAsync(Guid vmId, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse.Ok());

        public Task<ApiResponse> DestroyVmAsync(Guid vmId, CancellationToken cancellationToken = default)
            => Gated(GateDestroy);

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
            if (ReturnOutcomeUnknownOnNextCreateCheckpoint)
            {
                ReturnOutcomeUnknownOnNextCreateCheckpoint = false;
                if (InjectUnrelatedOnOutcomeUnknown)
                {
                    InjectUnrelatedOnOutcomeUnknown = false;
                    lock (CheckpointsCreated)
                    {
                        if (!CheckpointsByVm.TryGetValue(vmId, out var list)) CheckpointsByVm[vmId] = list = [];
                        list.Add(new BackendCheckpoint(Guid.NewGuid(), checkpointName, DateTimeOffset.UtcNow, ParentId: null, kind));
                    }
                }
                return ApiResponse<Guid>.Fail(
                    "stub: submitted but outcome unknown",
                    kind: ApiErrorKind.OutcomeUnknown);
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
            if (ThrowOnNextListCheckpoints)
            {
                ThrowOnNextListCheckpoints = false;
                throw new IOException("stub: list refused by backend");
            }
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
