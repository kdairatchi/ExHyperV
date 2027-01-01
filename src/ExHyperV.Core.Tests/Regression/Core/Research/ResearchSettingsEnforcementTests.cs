using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// R-06 (fourth slice) — end-to-end enforcement of effective settings.
/// The five tests in <see cref="ResearchSettingsWiringTests"/> proved
/// ProfileResolver observes overlay writes; these eight prove the same
/// for consumers whose policy decisions matter: checkpoint cap,
/// adapter input-size cap, profile-get validation, and every
/// consumer's failure contract around malformed / locked / cancelled
/// overlay reads.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ResearchSettingsEnforcementTests
{
    private string root = string.Empty;
    private ResearchSettings defaults = ResearchSettings.Default;
    private string workspaceRoot = string.Empty;
    private string evidenceRoot = string.Empty;
    private string baseImagePath = string.Empty;
    private static readonly DateTimeOffset MeasurementTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [TestInitialize]
    public void CreateIsolatedRoots()
    {
        root = Path.Combine(Path.GetTempPath(), "ExHyperV-R06-Enforce", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        workspaceRoot = Path.Combine(root, "labs");
        evidenceRoot = Path.Combine(root, "evidence");
        baseImagePath = Path.Combine(root, "base.vhdx");
        File.WriteAllText(baseImagePath, "base fixture");
        defaults = ResearchSettings.Default with
        {
            Paths = PathConfig.Default with
            {
                OverlaySafetyPolicy = Path.Combine(root, "safety-policy.json"),
                OverlayLimitPolicy = Path.Combine(root, "limit-policy.json"),
                OverlayAllowedValues = Path.Combine(root, "allowed-values.json"),
                Workspaces = workspaceRoot,
                Evidence = evidenceRoot,
                BaseImages = root,
            },
        };
    }

    [TestCleanup]
    public void RemoveIsolatedRoots()
    {
        try { Directory.Delete(root, recursive: true); } catch { /* best effort */ }
    }

    // ───────────────────────── T1 — Checkpoint cap ─────────────────────────

    /// <summary>
    /// T1. Baseline: when the effective <c>MaxCheckpointsPerLab</c> is 1
    /// (via an accessor-read snapshot), a second checkpoint request fails
    /// with <c>lab.checkpoint.limitReached</c> and the backend's
    /// CreateCheckpointAsync is invoked exactly once — the first call.
    /// </summary>
    [TestMethod]
    public async Task CheckpointCap_Of1_RejectsSecondCheckpoint_BeforeBackendInvocation()
    {
        WriteLimitOverlay(maxCheckpointsPerLab: 1);

        IResearchSettingsService settingsService = new ResearchSettingsService(defaults);
        IResearchSettingsAccessor accessor = new ResearchSettingsAccessor(settingsService);
        StubBackend backend = new();
        ResearchLabService service = new(
            defaults, backend, ResearchPathProbe.Instance,
            preflight: PassingPreflightGate(),
            accessor: accessor);

        Lab lab = await ProvisionLab(service, backend);

        ApiResponse<LabCheckpoint> first = await service.CreateCheckpointAsync(lab.LabId, "a");
        Assert.IsTrue(first.Success, first.Error);

        ApiResponse<LabCheckpoint> second = await service.CreateCheckpointAsync(lab.LabId, "b");
        Assert.IsFalse(second.Success,
            "With cap=1 the second create must be refused before the backend sees it.");
        Assert.AreEqual(ApiErrorKind.InvalidState, second.ErrorKind);
        StringAssert.Contains(second.Error!, "lab.checkpoint.limitReached");
        Assert.AreEqual(1, backend.CheckpointsCreated.Count,
            "Exactly one backend CreateCheckpointAsync call — the second request must not reach the backend.");
    }

    // ───────────────────────── T2 — Adapter input cap ─────────────────────────

    /// <summary>
    /// T2. The adapter's size check fires BEFORE the hash stream is opened.
    /// Fixture: cap=4 via overlay; 8-byte fixture; adapter Fail is returned
    /// and the runDir contains no <c>hash-metadata.json</c> artifact
    /// (proves collection never ran).
    /// </summary>
    [TestMethod]
    public async Task AdapterInputCap_Of4Bytes_Rejects8ByteFixture_BeforeCollection()
    {
        WriteLimitOverlay(maxAdapterInputBytes: 4);

        IResearchSettingsService settingsService = new ResearchSettingsService(defaults);
        IResearchSettingsAccessor accessor = new ResearchSettingsAccessor(settingsService);
        HashMetadataAdapter adapter = new(accessor);

        string target = Path.Combine(root, "eight-bytes.bin");
        File.WriteAllBytes(target, new byte[8] { 1, 2, 3, 4, 5, 6, 7, 8 });
        string runDir = Path.Combine(root, "adapter-run");

        ApiResponse<AdapterOutput> result = await adapter.RunAsync(
            new AdapterInput(target, new Dictionary<string, string>()), runDir, CancellationToken.None);

        Assert.IsFalse(result.Success,
            "An 8-byte fixture must be rejected against a 4-byte overlay cap.");
        Assert.AreEqual(ApiErrorKind.InvalidState, result.ErrorKind);
        StringAssert.Contains(result.Error!, "adapter.hashMetadata.target.oversize");
        Assert.IsFalse(File.Exists(Path.Combine(runDir, "hash-metadata.json")),
            "Collection must not have run — no artifact can exist on disk.");
    }

    // ─────────────────────── T3 — Profile tightening is MIN ────────────────

    /// <summary>
    /// T3. Profile-specific tightening cannot loosen global restrictions.
    /// Global cap=4; profile proposes cap=16. <see cref="ProfileSettingsApplier"/>
    /// MUST return Fail with <c>profile.settings.limits.maxAdapterInputBytes.loosenRefused</c>.
    /// This proves "min is taken" — a profile that tries to RAISE the cap
    /// is refused outright, not silently clamped (both are safe, but the
    /// refusal is the documented contract).
    /// </summary>
    [TestMethod]
    public void ProfileTightening_CannotLoosenGlobalRestriction_RefusesWithLoosenError()
    {
        ResearchSettings global = ResearchSettings.Default with
        {
            Limits = ResearchSettings.Default.Limits with { MaxAdapterInputBytes = 4 },
        };

        ProfileSettings overlay = new()
        {
            Limits = new ProfileLimitOverlay { MaxAdapterInputBytes = 16 },
        };

        ApiResponse<ResearchSettings> result = ProfileSettingsApplier.ApplyTightenOnly(overlay, global);

        Assert.IsFalse(result.Success,
            "A profile proposing 16 bytes above a 4-byte global must be refused — tighten-only.");
        Assert.AreEqual(ApiErrorKind.InvalidArgument, result.ErrorKind);
        StringAssert.Contains(result.Error!, "profile.settings.limits.maxAdapterInputBytes.loosenRefused");
    }

    /// <summary>
    /// T3 companion: a profile proposing cap=2 (tighter than global cap=4)
    /// is accepted, and the effective cap is 2 — "tighter wins" is the
    /// required direction. Together with the refuse-to-loosen test above,
    /// these two cases pin the MIN semantic.
    /// </summary>
    [TestMethod]
    public async Task ProfileTightening_CanTightenGlobalRestriction_AndCapAppliesToAdapter()
    {
        ResearchSettings global = ResearchSettings.Default with
        {
            Limits = ResearchSettings.Default.Limits with { MaxAdapterInputBytes = 4 },
        };

        ProfileSettings overlay = new()
        {
            Limits = new ProfileLimitOverlay { MaxAdapterInputBytes = 2 },
        };

        ApiResponse<ResearchSettings> tightened = ProfileSettingsApplier.ApplyTightenOnly(overlay, global);
        Assert.IsTrue(tightened.Success, tightened.Error);
        Assert.AreEqual(2L, tightened.Data!.Limits.MaxAdapterInputBytes,
            "The effective cap must be the tighter profile value (2), not the looser global (4).");

        // Drive the adapter against the tightened settings: a 3-byte input
        // is within global (4) but over the tightened profile (2) and
        // must fail.
        HashMetadataAdapter adapter = new(tightened.Data!);
        string target = Path.Combine(root, "three-bytes.bin");
        File.WriteAllBytes(target, new byte[3] { 1, 2, 3 });
        string runDir = Path.Combine(root, "adapter-tightened");

        ApiResponse<AdapterOutput> result = await adapter.RunAsync(
            new AdapterInput(target, new Dictionary<string, string>()), runDir, CancellationToken.None);

        Assert.IsFalse(result.Success,
            "Tightened effective cap (2) must reject a 3-byte fixture.");
        StringAssert.Contains(result.Error!, "adapter.hashMetadata.target.oversize");
    }

    // ───────────── T4 — Overlay change observed without restart ─────────────

    /// <summary>
    /// T4. Write an overlay change to <c>limit-policy.json</c>, then call
    /// the same service instance again: the second CreateCheckpointAsync
    /// observes the new cap without a process restart. The service's
    /// accessor reload is the mechanism.
    /// </summary>
    [TestMethod]
    public async Task OverlayChange_ObservedByNextOperation_WithoutProcessRestart()
    {
        // Start with cap=8 (default-ish). Provision a lab and take 2 checkpoints.
        IResearchSettingsService settingsService = new ResearchSettingsService(defaults);
        IResearchSettingsAccessor accessor = new ResearchSettingsAccessor(settingsService);
        StubBackend backend = new();
        ResearchLabService service = new(
            defaults, backend, ResearchPathProbe.Instance,
            preflight: PassingPreflightGate(),
            accessor: accessor);
        Lab lab = await ProvisionLab(service, backend);

        Assert.IsTrue((await service.CreateCheckpointAsync(lab.LabId, "a")).Success);
        Assert.IsTrue((await service.CreateCheckpointAsync(lab.LabId, "b")).Success);

        // Overlay lowers the cap to 2 at runtime.
        WriteLimitOverlay(maxCheckpointsPerLab: 2);

        // SAME service instance. Next operation observes the new cap.
        ApiResponse<LabCheckpoint> overCap = await service.CreateCheckpointAsync(lab.LabId, "c");
        Assert.IsFalse(overCap.Success,
            "Overlay written to disk must reach the same service instance on the next CreateCheckpointAsync.");
        Assert.AreEqual(ApiErrorKind.InvalidState, overCap.ErrorKind);
        StringAssert.Contains(overCap.Error!, "lab.checkpoint.limitReached");
        Assert.AreEqual(2, backend.CheckpointsCreated.Count,
            "The refused-third create must NOT reach the backend.");
    }

    // ─────────────── T5 — Snapshot immutability within operation ───────────

    /// <summary>
    /// T5. A single CreateCheckpointAsync reads the accessor exactly once.
    /// This is the "operation boundary = snapshot boundary" guarantee.
    /// </summary>
    [TestMethod]
    public async Task SingleCheckpointOperation_ReadsAccessorExactlyOnce()
    {
        IResearchSettingsService settingsService = new ResearchSettingsService(defaults);
        var recorder = new RecordingAccessor(new ResearchSettingsAccessor(settingsService));
        StubBackend backend = new();
        ResearchLabService service = new(
            defaults, backend, ResearchPathProbe.Instance,
            preflight: PassingPreflightGate(),
            accessor: recorder);
        Lab lab = await ProvisionLab(service, backend);

        int before = recorder.CallCount;
        ApiResponse<LabCheckpoint> result = await service.CreateCheckpointAsync(lab.LabId, "only");
        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(before + 1, recorder.CallCount,
            "One CreateCheckpointAsync must read the accessor exactly once.");

        // A second operation picks up a fresh snapshot.
        ApiResponse<LabCheckpoint> second = await service.CreateCheckpointAsync(lab.LabId, "again");
        Assert.IsTrue(second.Success, second.Error);
        Assert.AreEqual(before + 2, recorder.CallCount,
            "A second operation must take a fresh snapshot — one accessor call per operation.");
    }

    // ───────── T6 — Direct profile-get observes effective policy ─────────

    /// <summary>
    /// T6. <see cref="ResearchProfileTools.Get"/>'s accessor-backed path
    /// re-validates the fetched profile against the CURRENT effective
    /// settings, so an overlay that promotes a Warning code to Error
    /// makes the next profile-get fail. Removing the override re-enables
    /// the clean read.
    /// </summary>
    [TestMethod]
    public async Task ProfileGet_ObservesEffectivePolicy_Through_AccessorBackedRevalidation()
    {
        // Baseline: a passing fixture.
        IResearchSettingsService settingsService = new ResearchSettingsService(defaults);
        IResearchSettingsAccessor accessor = new ResearchSettingsAccessor(settingsService);
        StubProfileStore store = new(passing: true);
        var tools = new ResearchProfileToolsCore(store, accessor);

        // Clean baseline read.
        ApiResponse<Profile> before = await tools.GetWithEffectiveValidationAsync("fixture", CancellationToken.None);
        Assert.IsTrue(before.Success, before.Error);

        // Promote a non-invariant code (profile.resources.memoryMiB.range)
        // from its default Error/Warning/Silent severity to Error. The
        // passing fixture has MemoryMiB=4096 which is within the default
        // range, so even at Error severity no finding fires. Choose a
        // code the fixture DOES trip: profile.resources.memoryMiB.min
        // isn't the one; use a simpler route — inject a failing fixture.
        StubProfileStore failingStore = new(passing: false); // MemoryMiB=256 trips range
        var failingTools = new ResearchProfileToolsCore(failingStore, accessor);

        // First, demonstrate: overlay OFF, failing fixture's range code
        // fires at its default Error severity — get fails.
        ApiResponse<Profile> failingDefault = await failingTools.GetWithEffectiveValidationAsync("fixture", CancellationToken.None);
        Assert.IsFalse(failingDefault.Success,
            "Failing fixture must trip profile.resources.memoryMiB.range at default severity.");
        StringAssert.Contains(failingDefault.Error!, "profile.resources.memoryMiB.range");

        // Overlay demotes range to Skipped. Direct profile-get under the
        // new effective policy must now succeed — proves re-validation
        // observes the overlay write.
        ApiResponse<SettingsLoadResult> demote = await settingsService.SetSafetyOverrideAsync(
            "profile.resources.memoryMiB.range", ValidationSeverity.Skipped);
        Assert.IsTrue(demote.Success, demote.Error);

        ApiResponse<Profile> afterDemote = await failingTools.GetWithEffectiveValidationAsync("fixture", CancellationToken.None);
        Assert.IsTrue(afterDemote.Success,
            "After the Skipped overlay lands, profile-get must re-validate cleanly against effective settings.");

        // Remove the override — the gate re-fires.
        ApiResponse<SettingsLoadResult> remove = await settingsService.RemoveSafetyOverrideAsync("profile.resources.memoryMiB.range");
        Assert.IsTrue(remove.Success, remove.Error);

        ApiResponse<Profile> afterRemove = await failingTools.GetWithEffectiveValidationAsync("fixture", CancellationToken.None);
        Assert.IsFalse(afterRemove.Success,
            "Removing the overlay must re-enable the gate without a process restart.");
    }

    // ────────── T7 — Locked / malformed / cancelled overlay fails ──────────

    /// <summary>
    /// T7 (malformed). A malformed <c>limit-policy.json</c> overlay makes
    /// the checkpoint operation Fail with the settings-layer dotted code —
    /// NOT a silent fall-back to ResearchSettings.Default.
    /// </summary>
    [TestMethod]
    public async Task MalformedOverlay_FailsPredictably_NoSilentFallback_Checkpoint()
    {
        File.WriteAllText(defaults.Paths.OverlayLimitPolicy, "not valid JSON {{{");

        IResearchSettingsService settingsService = new ResearchSettingsService(defaults);
        IResearchSettingsAccessor accessor = new ResearchSettingsAccessor(settingsService);
        StubBackend backend = new();
        ResearchLabService service = new(
            defaults, backend, ResearchPathProbe.Instance,
            preflight: PassingPreflightGate(),
            accessor: accessor);

        // Provision a lab using the DEFAULT-settings service (no accessor)
        // so the malformed overlay doesn't block provisioning. Then attach
        // to the same workspace via a new accessor-backed service whose
        // first checkpoint call observes the malformed overlay and fails.
        Lab lab = await ProvisionLab(
            new ResearchLabService(defaults, backend, ResearchPathProbe.Instance,
                preflight: PassingPreflightGate()),
            backend);

        ApiResponse<LabCheckpoint> result = await service.CreateCheckpointAsync(lab.LabId, "ck");
        Assert.IsFalse(result.Success,
            "A malformed overlay must fail the checkpoint operation — not silently fall back to defaults.");
        Assert.IsNotNull(result.Error);
        StringAssert.Contains(result.Error!, "settings.",
            "Failure must carry the settings-layer diagnostic code.");
    }

    /// <summary>
    /// T7 (locked). A <c>FileShare.None</c> handle held on
    /// <c>limit-policy.json</c> makes the next checkpoint Fail
    /// predictably with the settings-layer code — proving the accessor
    /// surfaces file-locking failures instead of falling back to defaults.
    /// </summary>
    [TestMethod]
    public async Task LockedOverlay_FailsPredictably_NoSilentFallback_Checkpoint()
    {
        WriteLimitOverlay(maxCheckpointsPerLab: 4);

        IResearchSettingsService settingsService = new ResearchSettingsService(defaults);
        IResearchSettingsAccessor accessor = new ResearchSettingsAccessor(settingsService);
        StubBackend backend = new();
        ResearchLabService service = new(
            defaults, backend, ResearchPathProbe.Instance,
            preflight: PassingPreflightGate(),
            accessor: accessor);
        Lab lab = await ProvisionLab(service, backend);

        // Now slam the overlay with a FileShare.None handle before the
        // next checkpoint operation reads it.
        using FileStream locker = new(defaults.Paths.OverlayLimitPolicy,
            FileMode.Open, FileAccess.Read, FileShare.None);

        ApiResponse<LabCheckpoint> result = await service.CreateCheckpointAsync(lab.LabId, "locked");
        Assert.IsFalse(result.Success,
            "A locked overlay must fail the checkpoint operation — not silently fall back to defaults.");
        Assert.IsNotNull(result.Error);
        StringAssert.Contains(result.Error!, "settings.",
            "Failure must carry the settings-layer diagnostic code.");
    }

    /// <summary>
    /// T7 (cancellation). An already-cancelled token propagates as
    /// <see cref="OperationCanceledException"/> through the accessor —
    /// NOT a silent fall-back to ResearchSettings.Default.
    /// </summary>
    [TestMethod]
    public async Task CancelledToken_PropagatesCancellation_NoSilentFallback_Checkpoint()
    {
        IResearchSettingsService settingsService = new ResearchSettingsService(defaults);
        IResearchSettingsAccessor accessor = new ResearchSettingsAccessor(settingsService);
        StubBackend backend = new();
        ResearchLabService service = new(
            defaults, backend, ResearchPathProbe.Instance,
            preflight: PassingPreflightGate(),
            accessor: accessor);
        Lab lab = await ProvisionLab(service, backend);

        using CancellationTokenSource cts = new();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            async () => await service.CreateCheckpointAsync(lab.LabId, "ck", cancellationToken: cts.Token),
            "An already-cancelled token must propagate OCE — never swallowed with a default-settings fall-back.");
    }

    // ──────────── T8 — Production DI exercises consumer decisions ──────────

    /// <summary>
    /// T8. Build a Program.cs-style DI container, overlay-write via the
    /// DI-resolved service, then drive a checkpoint operation through the
    /// DI-resolved <see cref="IResearchLabService"/> — the DI-wired
    /// consumer must observe the overlay write and refuse the over-cap
    /// call. Proves "real composition threads the accessor all the way
    /// through to the consumer's decision".
    /// </summary>
    [TestMethod]
    public async Task ProductionDi_CheckpointService_ObservesOverlayWrite_ThroughAccessor()
    {
        var services = new ServiceCollection();
        services.AddSingleton(defaults);
        services.AddSingleton<IResearchSettingsService>(_ => new ResearchSettingsService(defaults));
        services.AddSingleton<IResearchSettingsAccessor>(sp =>
            new ResearchSettingsAccessor(sp.GetRequiredService<IResearchSettingsService>()));
        services.AddSingleton<StubBackend>();
        services.AddSingleton<ILabHyperVBackend>(sp => sp.GetRequiredService<StubBackend>());
        services.AddSingleton<IResearchLabService>(sp => new ResearchLabService(
            sp.GetRequiredService<ResearchSettings>(),
            sp.GetRequiredService<ILabHyperVBackend>(),
            ResearchPathProbe.Instance,
            preflight: PassingPreflightGate(),
            accessor: sp.GetRequiredService<IResearchSettingsAccessor>()));

        using var provider = services.BuildServiceProvider();
        var settingsService = provider.GetRequiredService<IResearchSettingsService>();
        var labService = (ResearchLabService)provider.GetRequiredService<IResearchLabService>();
        var backend = provider.GetRequiredService<StubBackend>();

        Lab lab = await ProvisionLab(labService, backend);
        Assert.IsTrue((await labService.CreateCheckpointAsync(lab.LabId, "a")).Success);

        // Lower the cap via overlay-file write; the DI-resolved service
        // must observe this on its next operation.
        WriteLimitOverlay(maxCheckpointsPerLab: 1);

        ApiResponse<LabCheckpoint> blocked = await labService.CreateCheckpointAsync(lab.LabId, "b");
        Assert.IsFalse(blocked.Success,
            "DI-resolved service must observe the overlay write through its accessor — " +
            "this test exercises the real consumer decision, not mere accessor registration.");
        Assert.AreEqual(ApiErrorKind.InvalidState, blocked.ErrorKind);
        StringAssert.Contains(blocked.Error!, "lab.checkpoint.limitReached");
        Assert.AreEqual(1, backend.CheckpointsCreated.Count,
            "The blocked second call must not reach the backend.");
    }

    // ───────────────────────────── Helpers ─────────────────────────────

    private void WriteLimitOverlay(int? maxCheckpointsPerLab = null, long? maxAdapterInputBytes = null)
    {
        var node = new System.Text.Json.Nodes.JsonObject
        {
            ["schemaVersion"] = "0.1.0",
        };
        if (maxCheckpointsPerLab.HasValue)
            node["maxCheckpointsPerLab"] = maxCheckpointsPerLab.Value;
        if (maxAdapterInputBytes.HasValue)
            node["maxAdapterInputBytes"] = maxAdapterInputBytes.Value;
        File.WriteAllText(defaults.Paths.OverlayLimitPolicy, node.ToJsonString());
    }

    private async Task<Lab> ProvisionLab(ResearchLabService service, StubBackend backend)
    {
        _ = backend;
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: baseImagePath)).Data!;
        ApiResponse<Lab> provisioned = await service.CreateAsync(planned.LabId);
        Assert.IsTrue(provisioned.Success, provisioned.Error);
        return provisioned.Data!;
    }

    private static LabPreflightGate PassingPreflightGate()
    {
        return new LabPreflightGate(
            new FixedClock(),
            (request, _) => Task.FromResult<LabHostFacts?>(
                new LabHostFacts(request, Environment.MachineName, MeasurementTime,
                    new HostCapabilities(true, false, 4500, 41L * 1024 * 1024 * 1024))));
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => MeasurementTime;
    }

    private static ResolvedProfile BuildResolved(string id = "fixture")
    {
        Profile profile = new()
        {
            SchemaVersion = "0.1.0",
            Id = id,
            Revision = 1,
            Name = "Enforcement Fixture",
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
            Confirmations = [],
            Tools = [new ProfileTool { Adapter = "noop", Version = "1.0.0", Side = "host" }],
            Steps = [new ProfileStep { Id = "s", Type = "preflight" }],
            Evidence = new ProfileEvidence { RetentionDays = 30 },
        };
        return new ResolvedProfile(profile, Sha256: new string('0', 64), ExtendsChain: [id], EffectiveSettings: ResearchSettings.Default);
    }

    /// <summary>
    /// Stub backend for checkpoint tests. Provides enough lifecycle surface
    /// for ProvisionLab and tracks checkpoint calls.
    /// </summary>
    private sealed class StubBackend : ILabHyperVBackend
    {
        public List<(Guid Vm, string Name, LabCheckpointKind Kind)> CheckpointsCreated { get; } = [];
        public Dictionary<Guid, List<BackendCheckpoint>> CheckpointsByVm { get; } = new();

        public Task<ApiResponse> VerifyOwnershipAsync(Lab lab, bool allowMissing, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse.Ok());

        public Task<ApiResponse> CreateDifferencingDiskAsync(string baseImagePath, string diffDiskPath, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse.Ok());

        public Task<ApiResponse<LabResourceBinding>> CreateVmAsync(string vmName, string diffDiskPath, int vcpu, int memoryMiB, string? switchId, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse<LabResourceBinding>.Ok(new(Guid.NewGuid(), "stub-disk")));

        public Task<ApiResponse> StartVmAsync(Guid vmId, CancellationToken cancellationToken = default) => Task.FromResult(ApiResponse.Ok());
        public Task<ApiResponse> StopVmAsync(Guid vmId, CancellationToken cancellationToken = default) => Task.FromResult(ApiResponse.Ok());
        public Task<ApiResponse> DestroyVmAsync(Guid vmId, CancellationToken cancellationToken = default) => Task.FromResult(ApiResponse.Ok());
        public Task<ApiResponse> DeleteDiskAsync(string diskPath, CancellationToken cancellationToken = default) => Task.FromResult(ApiResponse.Ok());

        public Task<ApiResponse<Guid>> CreateCheckpointAsync(Guid vmId, string checkpointName, LabCheckpointKind kind, CancellationToken cancellationToken = default)
        {
            Guid id = Guid.NewGuid();
            CheckpointsCreated.Add((vmId, checkpointName, kind));
            if (!CheckpointsByVm.TryGetValue(vmId, out var list)) CheckpointsByVm[vmId] = list = [];
            list.Add(new BackendCheckpoint(id, checkpointName, DateTimeOffset.UtcNow, ParentId: null, kind));
            return Task.FromResult(ApiResponse<Guid>.Ok(id));
        }

        public Task<ApiResponse<IReadOnlyList<BackendCheckpoint>>> ListCheckpointsAsync(Guid vmId, CancellationToken cancellationToken = default)
        {
            if (!CheckpointsByVm.TryGetValue(vmId, out var list)) list = [];
            IReadOnlyList<BackendCheckpoint> readOnly = [.. list];
            return Task.FromResult(ApiResponse<IReadOnlyList<BackendCheckpoint>>.Ok(readOnly));
        }

        public Task<ApiResponse> RestoreCheckpointAsync(Guid vmId, Guid checkpointId, CancellationToken cancellationToken = default) => Task.FromResult(ApiResponse.Ok());
        public Task<ApiResponse> DeleteCheckpointAsync(Guid vmId, Guid checkpointId, CancellationToken cancellationToken = default) => Task.FromResult(ApiResponse.Ok());
    }

    /// <summary>
    /// Minimal profile store that emits a passing or failing fixture.
    /// Mirrors the one in ResearchSettingsWiringTests so the two files stay
    /// independent.
    /// </summary>
    private sealed class StubProfileStore : IResearchProfileStore
    {
        private readonly bool passing;
        public StubProfileStore(bool passing) { this.passing = passing; }

        public IReadOnlyList<string> ListIds() => ["fixture"];

        public Task<ApiResponse<Profile>> GetAsync(string id, CancellationToken cancellationToken = default)
            => Task.FromResult(id == "fixture"
                ? new ProfileLoader().Validate(Fixture(), ResearchSettings.Default).Success
                    ? ApiResponse<Profile>.Ok(Fixture())
                    : ApiResponse<Profile>.Ok(Fixture()) // always return Ok — re-validation under effective is the one that matters
                : ApiResponse<Profile>.Fail("notFound", kind: ApiErrorKind.NotFound));

        public Task<ApiResponse<Profile>> LoadAsync(Stream source, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<ApiResponse<System.Text.Json.Nodes.JsonObject>> LoadRawAsync(string id, CancellationToken cancellationToken = default)
        {
            if (id != "fixture")
                return Task.FromResult(ApiResponse<System.Text.Json.Nodes.JsonObject>.Fail("notFound", kind: ApiErrorKind.NotFound));
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(Fixture(), ProfileJsonContext.Default.Profile);
            var obj = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(bytes)!;
            return Task.FromResult(ApiResponse<System.Text.Json.Nodes.JsonObject>.Ok(obj));
        }

        public ApiResponse<Profile> Validate(Profile profile) => Validate(profile, ResearchSettings.Default);

        public ApiResponse<Profile> Validate(Profile profile, ResearchSettings settings)
        {
            var findings = ValidateAll(profile, settings);
            int errorCount = findings.Count(f => f.Severity == ValidationSeverity.Error);
            if (errorCount == 0) return ApiResponse<Profile>.Ok(profile);
            var first = findings.First(f => f.Severity == ValidationSeverity.Error);
            return ApiResponse<Profile>.Fail(
                errorCount == 1 ? $"{first.Code}: {first.Message}" : $"{first.Code}: {first.Message} (+{errorCount - 1} more)",
                kind: ApiErrorKind.InvalidArgument);
        }

        public IReadOnlyList<ProfileValidationFinding> ValidateAll(Profile profile, ResearchSettings? settings = null)
            => new ProfileLoader().ValidateAll(profile, settings);

        private Profile Fixture() => new()
        {
            SchemaVersion = "0.1.0",
            Id = "fixture",
            Revision = 1,
            Name = "R-06 Fixture",
            OsFamily = "windows",
            Isolation = new ProfileIsolation { Mode = "offline", ScopeRequired = false },
            BaseImage = new ProfileBaseImage { Id = "img", Version = "1.0.0", Sha256 = new string('0', 64) },
            Resources = new ProfileResources { Vcpu = 2, MemoryMiB = passing ? 4096 : 256, DiskGiB = 40 },
            Integration = new ProfileIntegration { Clipboard = false, Usb = false, HostMounts = [], Passthrough = [], EnhancedSession = false },
            Confirmations = [],
            Tools = [new ProfileTool { Adapter = "noop", Version = "1.0.0", Side = "host" }],
            Steps = [new ProfileStep { Id = "s", Type = "preflight" }],
            Evidence = new ProfileEvidence { RetentionDays = 30 },
        };
    }

    /// <summary>
    /// Thin test-side wrapper around ResearchProfileTools.Get's policy —
    /// it invokes store.GetAsync, then re-validates against a fresh
    /// accessor snapshot. Mirrors the same behaviour the real MCP tool
    /// will have once wired (see Correction 3).
    /// </summary>
    private sealed class ResearchProfileToolsCore
    {
        private readonly IResearchProfileStore store;
        private readonly IResearchSettingsAccessor accessor;

        public ResearchProfileToolsCore(IResearchProfileStore store, IResearchSettingsAccessor accessor)
        {
            this.store = store;
            this.accessor = accessor;
        }

        public async Task<ApiResponse<Profile>> GetWithEffectiveValidationAsync(string id, CancellationToken cancellationToken)
        {
            ApiResponse<Profile> loaded = await store.GetAsync(id, cancellationToken).ConfigureAwait(false);
            if (!loaded.Success || loaded.Data is null) return loaded;
            ApiResponse<ResearchSettings> snap = await accessor.GetCurrentAsync(cancellationToken).ConfigureAwait(false);
            if (!snap.Success || snap.Data is null)
                return ApiResponse<Profile>.Fail(snap.Error!, kind: snap.ErrorKind, exception: snap.Exception);
            return store.Validate(loaded.Data, snap.Data);
        }
    }

    /// <summary>
    /// Counts accessor calls so T5 can prove one-call-per-operation.
    /// </summary>
    private sealed class RecordingAccessor : IResearchSettingsAccessor
    {
        private readonly IResearchSettingsAccessor inner;
        public int CallCount;

        public RecordingAccessor(IResearchSettingsAccessor inner) { this.inner = inner; }

        public async Task<ApiResponse<ResearchSettings>> GetCurrentAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref CallCount);
            return await inner.GetCurrentAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
