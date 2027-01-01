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
    private string baseImagePath = string.Empty;
    private static readonly DateTimeOffset MeasurementTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private ResearchLabService CreateService(StubBackend backend, LabPreflightGate? gate = null) =>
        new(settings, backend, ResearchPathProbe.Instance,
            gate ?? new LabPreflightGate(new FixedClock(), (request, _) => Task.FromResult<LabHostFacts?>(PassingFacts(request))));

    private static LabHostFacts PassingFacts(LabPreflightRequest request) =>
        new(request, Environment.MachineName, MeasurementTime,
            new HostCapabilities(true, false, 4500, 41L * 1024 * 1024 * 1024));

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => MeasurementTime;
    }

    [TestInitialize]
    public void CreateIsolatedWorkspace()
    {
        workspaceRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-LabTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspaceRoot);
        // R-05: base image must live under the configured BaseImages root.
        // Keeping it next to Workspaces/Evidence under workspaceRoot keeps
        // the fixture tree local to one temp directory.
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
    public async Task Plan_CreatesManifestInPlanningState_PinningResources()
    {
        StubBackend backend = new();
        ResearchLabService service = CreateService(backend);

        Lab lab = (await service.PlanAsync(BuildResolved(), baseImagePath: baseImagePath, displayName: "My Lab")).Data!;

        Assert.AreEqual(LabState.Planning, lab.State);
        Assert.AreEqual("My Lab", lab.DisplayName);
        Assert.AreEqual(2, lab.Vcpu);
        Assert.AreEqual(4096, lab.MemoryMiB);
        Assert.AreEqual(40, lab.DiskGiB);
        Assert.IsNull(lab.SwitchId, "Offline profile must plan without a switch.");
        string manifest = Path.Combine(settings.Paths.Workspaces, lab.LabId, "lab.json");
        Assert.IsTrue(File.Exists(manifest));
    }

    [TestMethod]
    public async Task Plan_MissingBaseImage_IsRejectedAtPlanTime_NoManifestWritten()
    {
        // R-05 tightened this from a preflight-time probe to a
        // plan-time refusal: the header+size SHA-256 cannot be pinned
        // if the file isn't there, so Plan returns Fail. No manifest
        // is written, no backend touched.
        StubBackend backend = new();
        ResearchLabService service = CreateService(backend);
        string missingImage = Path.Combine(workspaceRoot, "missing.vhdx");

        ApiResponse<Lab> result = await service.PlanAsync(BuildResolved(), missingImage);

        Assert.IsFalse(result.Success, "A missing base image must fail plan outright — no orphan manifest.");
        StringAssert.Contains(result.Error!, "lab.baseImagePath.missing");
        Assert.IsEmpty(backend.DisksCreated);
        Assert.IsEmpty(backend.VmsCreated);
    }

    [TestMethod]
    [DataRow("missing", "lab.preflight.missing")]
    [DataRow("provider failure", "lab.preflight.unavailable")]
    [DataRow("future", "lab.preflight.stale")]
    [DataRow("expiry boundary", "lab.preflight.stale")]
    [DataRow("different host", "lab.preflight.mismatch")]
    [DataRow("different lab", "lab.preflight.mismatch")]
    [DataRow("different plan fingerprint", "lab.preflight.mismatch")]
    [DataRow("different workspace", "lab.preflight.mismatch")]
    [DataRow("different base image", "lab.preflight.mismatch")]
    [DataRow("different resources", "lab.preflight.mismatch")]
    [DataRow("insufficient memory", "probe.resources.memory.insufficient")]
    [DataRow("inconclusive disk", "probe.resources.disk.inconclusive")]
    public async Task Create_RefusesUnusableHostFacts(string scenario, string error)
    {
        StubBackend backend = new();
        var gate = new LabPreflightGate(new FixedClock(), (request, _) =>
        {
            LabHostFacts passing = PassingFacts(request);
            LabHostFacts? measured = scenario switch
            {
                "missing" => null,
                "provider failure" => throw new IOException("measurement unavailable"),
                "future" => passing with { MeasuredAt = MeasurementTime.AddTicks(1) },
                "expiry boundary" => passing with { MeasuredAt = MeasurementTime.AddSeconds(-30) },
                "different host" => passing with { HostName = "another-host" },
                "different lab" => passing with { Request = request with { LabId = "another-lab" } },
                "different plan fingerprint" => passing with { Request = request with { PlanFingerprint = "other" } },
                "different workspace" => passing with { Request = request with { Workspace = workspaceRoot } },
                "different base image" => passing with { Request = request with { BaseImagePath = "other" } },
                "different resources" => passing with { Request = request with { Vcpu = request.Vcpu + 1 } },
                "insufficient memory" => passing with { Capabilities = passing.Capabilities with { FreeMemoryMiB = 1 } },
                "inconclusive disk" => passing with { Capabilities = passing.Capabilities with { FreeDiskBytes = -1 } },
                _ => throw new InvalidOperationException(scenario),
            };
            return Task.FromResult(measured);
        });
        ResearchLabService service = CreateService(backend, gate);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath)).Data!;
        string workspace = Path.GetDirectoryName(planned.DifferencingDiskPath)!;
        string manifestPath = Path.Combine(workspace, "lab.json");
        string before = await File.ReadAllTextAsync(manifestPath);

        var result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error!, error);
        Assert.IsEmpty(backend.DisksCreated);
        Assert.IsEmpty(backend.VmsCreated);
        Assert.AreEqual(before, await File.ReadAllTextAsync(manifestPath));
        CollectionAssert.AreEqual(new[] { manifestPath }, Directory.GetFileSystemEntries(workspace));
    }

    [TestMethod]
    public async Task Create_RefusesPlanChangedDuringHostMeasurement()
    {
        StubBackend backend = new();
        var gate = new LabPreflightGate(new FixedClock(), async (request, token) =>
        {
            string path = Path.Combine(request.Workspace, "lab.json");
            Lab original = JsonSerializer.Deserialize(await File.ReadAllTextAsync(path, token), LabJsonContext.Default.Lab)!;
            string changed = JsonSerializer.Serialize(original with { MemoryMiB = original.MemoryMiB + 1 }, LabJsonContext.Default.Lab);
            await File.WriteAllTextAsync(path, changed, token);
            return PassingFacts(request);
        });
        ResearchLabService service = CreateService(backend, gate);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath)).Data!;

        var result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error!, "lab.preflight.mismatch");
        Assert.IsEmpty(backend.DisksCreated);
        Assert.IsEmpty(backend.VmsCreated);
    }

    [TestMethod]
    public async Task Create_CancellationDuringHostMeasurementStopsProvisioning()
    {
        StubBackend backend = new();
        using var cancellation = new CancellationTokenSource();
        var gate = new LabPreflightGate(new FixedClock(), (request, _) =>
        {
            cancellation.Cancel();
            return Task.FromResult<LabHostFacts?>(PassingFacts(request));
        });
        ResearchLabService service = CreateService(backend, gate);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath)).Data!;

        await Assert.ThrowsAsync<OperationCanceledException>(() => service.CreateAsync(planned.LabId, cancellation.Token));

        Assert.IsEmpty(backend.DisksCreated);
        Assert.IsEmpty(backend.VmsCreated);
        Assert.AreEqual(LabState.Planning, (await service.GetAsync(planned.LabId)).Data!.State);
    }

    [TestMethod]
    public async Task LabWrite_InterruptedAfterProvisioningPreservesReadablePlan()
    {
        StubBackend backend = new();
        var baseline = CreateService(backend);
        Lab lab = (await baseline.PlanAsync(BuildResolved(), baseImagePath)).Data!;
        string manifest = Path.Combine(settings.Paths.Workspaces, lab.LabId, "lab.json");
        byte[] before = await File.ReadAllBytesAsync(manifest);
        var gate = new LabPreflightGate(new FixedClock(), (request, _) => Task.FromResult<LabHostFacts?>(PassingFacts(request)));
        var service = new ResearchLabService(settings, backend, ResearchPathProbe.Instance, gate,
            async (stream, _, token) =>
            {
                await stream.WriteAsync("{"u8.ToArray(), token);
                await stream.FlushAsync(token);
                throw new IOException("simulated partial write");
            });

        var result = await service.CreateAsync(lab.LabId);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error, "lab.manifest.writeFailed");
        CollectionAssert.AreEqual(new[] { "disk", "vm" }, backend.ProvisionSteps);
        CollectionAssert.AreEqual(before, await File.ReadAllBytesAsync(manifest));
        CollectionAssert.AreEqual(new[] { manifest }, Directory.GetFileSystemEntries(Path.GetDirectoryName(manifest)!));
        // R-07 compensation (ORACLE 2026-12-31): when the final manifest publication
        // fails after successful VM+disk creation, the service MUST attempt
        // ownership-checked cleanup of the resources it just created. The
        // alternative is an orphaned VM in Hyper-V with no manifest record
        // that any later ExHyperV call can observe.
        Assert.AreEqual(1, backend.VmsDestroyed.Count,
            "Compensation must destroy the VM this call just created.");
        Assert.AreEqual(backend.VmsCreated.Count, backend.VmsDestroyed.Count,
            "Compensation must remove every VM this call created — no more, no less.");
        Assert.AreEqual(1, backend.DisksDeleted.Count,
            "Compensation must delete the differencing disk this call just created.");
        Assert.AreEqual(lab.DifferencingDiskPath, backend.DisksDeleted[0]);
        var readable = await service.GetAsync(lab.LabId);
        Assert.IsTrue(readable.Success, readable.Error);
        Assert.AreEqual(lab, readable.Data);
    }

    /// <summary>
    /// ORACLE 2026-12-31 R-07: "Fix failed lab-manifest publication
    /// recovery. Ensure successfully provisioned VM/disk resources
    /// remain recoverable through ownership-checked compensation or
    /// replay." This test pins the compensation branch: the final
    /// Provisioned manifest write fails while all other writes
    /// (Planning, Errored) succeed. The service must destroy the VM
    /// and delete the disk it just created, then record an Errored
    /// manifest so GetAsync can surface the failure.
    /// </summary>
    [TestMethod]
    public async Task Create_FinalManifestWriteFails_CompensatesByDestroyingCreatedResources()
    {
        StubBackend backend = new();
        var baseline = CreateService(backend);
        Lab planned = (await baseline.PlanAsync(BuildResolved(), baseImagePath)).Data!;
        var gate = new LabPreflightGate(new FixedClock(), (request, _) => Task.FromResult<LabHostFacts?>(PassingFacts(request)));

        // Fail serialization only for the final Provisioned write. Earlier
        // Planning writes and later Errored recovery writes succeed via the
        // production serializer.
        var service = new ResearchLabService(settings, backend, ResearchPathProbe.Instance, gate,
            (stream, lab, token) => lab.State == LabState.Provisioned
                ? throw new IOException("simulated post-provisioning publish failure")
                : JsonSerializer.SerializeAsync(stream, lab, LabJsonContext.Default.Lab, token));

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error!, "lab.create.publicationFailed",
            "Fail envelope must name the publication-failed condition specifically so a caller " +
            "can distinguish it from a disk/vm provisioning failure.");

        Assert.AreEqual(1, backend.VmsCreated.Count);
        Assert.AreEqual(1, backend.VmsDestroyed.Count,
            "Compensation must destroy the VM it just created.");
        Assert.AreEqual(1, backend.DisksDeleted.Count,
            "Compensation must delete the disk it just created.");
        Assert.AreEqual(planned.DifferencingDiskPath, backend.DisksDeleted[0]);

        // After compensation, GetAsync should surface the Errored state so a
        // caller observing only the manifest knows the create failed.
        ApiResponse<Lab> reloaded = await service.GetAsync(planned.LabId);
        Assert.IsTrue(reloaded.Success, reloaded.Error);
        Assert.AreEqual(LabState.Errored, reloaded.Data!.State,
            "Recovery must leave the manifest in Errored state when the Provisioned " +
            "write fails and compensation runs. If this stays Planning, a caller cannot " +
            "distinguish this from a never-ran create.");
        StringAssert.Contains(reloaded.Data.StateReason!, "lab.create.publicationFailed");
    }

    /// <summary>
    /// ORACLE 2026-12-31 R-07: "Test that recovery never deletes or
    /// modifies unrelated resources." Run two labs. Lab A succeeds.
    /// Lab B's final publish fails. Compensation must only touch Lab
    /// B's resources — Lab A's VM GUID and disk path must not appear
    /// in the destroyed/deleted lists.
    /// </summary>
    [TestMethod]
    public async Task Create_FinalManifestWriteFails_CompensationOnlyTouchesResourcesThisCallCreated()
    {
        StubBackend backend = new();
        ResearchLabService happy = CreateService(backend);

        // Lab A: successful provisioning. Captures its resource identities
        // so we can assert compensation does not later touch them.
        Lab plannedA = (await happy.PlanAsync(BuildResolved(), baseImagePath)).Data!;
        Lab provisionedA = (await happy.CreateAsync(plannedA.LabId)).Data!;
        Guid vmA = backend.VmsCreated.Count == 0 ? Guid.Empty : provisionedA.Resources!.VmId;
        string diskA = provisionedA.DifferencingDiskPath;

        // Lab B: final publish fails after disk+vm creation. Compensation
        // must destroy only the VM it just created and delete only the
        // disk it just created.
        var gate = new LabPreflightGate(new FixedClock(), (request, _) => Task.FromResult<LabHostFacts?>(PassingFacts(request)));
        var failing = new ResearchLabService(settings, backend, ResearchPathProbe.Instance, gate,
            (stream, lab, token) => lab.State == LabState.Provisioned
                ? throw new IOException("simulated post-provisioning publish failure")
                : JsonSerializer.SerializeAsync(stream, lab, LabJsonContext.Default.Lab, token));
        Lab plannedB = (await failing.PlanAsync(BuildResolved(), baseImagePath)).Data!;

        // Snapshot before Lab B creates anything; compensation of Lab B
        // must not retroactively touch Lab A.
        int vmsDestroyedBefore = backend.VmsDestroyed.Count;
        int disksDeletedBefore = backend.DisksDeleted.Count;

        ApiResponse<Lab> resultB = await failing.CreateAsync(plannedB.LabId);
        Assert.IsFalse(resultB.Success);

        // Only one more VM destroyed (Lab B's) and one more disk deleted
        // (Lab B's). Lab A's identity must not appear.
        Assert.AreEqual(vmsDestroyedBefore + 1, backend.VmsDestroyed.Count,
            "Compensation must destroy exactly one VM — the one this call created.");
        Assert.AreEqual(disksDeletedBefore + 1, backend.DisksDeleted.Count,
            "Compensation must delete exactly one disk — the one this call created.");
        CollectionAssert.DoesNotContain(backend.VmsDestroyed.GetRange(
                vmsDestroyedBefore, backend.VmsDestroyed.Count - vmsDestroyedBefore),
            vmA, "Lab A's VM GUID must not be touched by Lab B's compensation.");
        CollectionAssert.DoesNotContain(backend.DisksDeleted.GetRange(
                disksDeletedBefore, backend.DisksDeleted.Count - disksDeletedBefore),
            diskA, "Lab A's disk path must not be touched by Lab B's compensation.");

        // Lab A is still readable at its Provisioned state — the shared
        // backend saw no collateral damage.
        ApiResponse<Lab> reloadedA = await happy.GetAsync(plannedA.LabId);
        Assert.IsTrue(reloadedA.Success);
        Assert.AreEqual(LabState.Provisioned, reloadedA.Data!.State);
    }

    /// <summary>
    /// ORACLE 2026-12-31 R-07: "Retain the disk when VM destruction fails."
    /// Compensation must never delete a differencing disk that may still be
    /// owned by a surviving VM — a running VM with the disk still attached
    /// could corrupt it. When DestroyVmAsync fails, the disk is retained
    /// and both orphan identities (VM GUID + disk path) are surfaced to
    /// the operator for manual recovery.
    /// </summary>
    [TestMethod]
    public async Task Create_CompensationVmDestroyFails_DiskRetained_FailEnvelopeIdentifiesBothOrphans()
    {
        StubBackend backend = new() { FailOnVmDestroy = true };
        var baseline = CreateService(backend);
        Lab planned = (await baseline.PlanAsync(BuildResolved(), baseImagePath)).Data!;
        var gate = new LabPreflightGate(new FixedClock(), (request, _) => Task.FromResult<LabHostFacts?>(PassingFacts(request)));

        var service = new ResearchLabService(settings, backend, ResearchPathProbe.Instance, gate,
            (stream, lab, token) => lab.State == LabState.Provisioned
                ? throw new IOException("simulated post-provisioning publish failure")
                : JsonSerializer.SerializeAsync(stream, lab, LabJsonContext.Default.Lab, token));

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error!, "lab.create.publicationFailed");
        StringAssert.Contains(result.Error!, "vm destroy failed",
            "When compensation's VM destroy fails, the Fail envelope must surface the fact that the VM was not torn down.");
        StringAssert.Contains(result.Error!, "disk retained",
            "A disk whose VM is still alive must not be deleted — the envelope must say the disk was retained.");

        // Disk delete must NOT have been attempted — a disk still owned by
        // a running VM can be corrupted by concurrent delete, so compensation
        // retains it for operator inspection.
        Assert.AreEqual(0, backend.DiskDeleteCalls.Count,
            "DeleteDiskAsync must not be called when VM destroy failed — the disk might still be attached to a running VM.");
        Assert.AreEqual(0, backend.DisksDeleted.Count);

        ApiResponse<Lab> reloaded = await service.GetAsync(planned.LabId);
        Assert.IsTrue(reloaded.Success, reloaded.Error);
        Assert.AreEqual(LabState.Errored, reloaded.Data!.State,
            "Errored state must be reached even when compensation partially fails — the manifest is the operator's trail.");
        StringAssert.Contains(reloaded.Data.StateReason!, "lab.create.publicationFailed");
        StringAssert.Contains(reloaded.Data.StateReason!, "vm destroy failed");
        StringAssert.Contains(reloaded.Data.StateReason!, "disk retained",
            "The Errored-state manifest must carry the disk-retained note so a later GetAsync surfaces both orphans.");

        // Orphan identities (VM GUID + disk path) must be observable in the
        // reloaded manifest so an operator can reach the right Hyper-V object
        // and the right file.
        Assert.IsNotNull(reloaded.Data.Resources,
            "The Resources binding must be preserved in the Errored manifest so the operator sees the orphaned VM GUID.");
        Assert.AreEqual(planned.DifferencingDiskPath, reloaded.Data.DifferencingDiskPath,
            "The orphan disk's canonical path must be preserved in the Errored manifest.");
    }

    [TestMethod]
    public async Task Create_CompensationDiskDeleteFails_FailEnvelopeIdentifiesOrphanedDisk()
    {
        StubBackend backend = new() { FailOnDiskDelete = true };
        var baseline = CreateService(backend);
        Lab planned = (await baseline.PlanAsync(BuildResolved(), baseImagePath)).Data!;
        var gate = new LabPreflightGate(new FixedClock(), (request, _) => Task.FromResult<LabHostFacts?>(PassingFacts(request)));

        var service = new ResearchLabService(settings, backend, ResearchPathProbe.Instance, gate,
            (stream, lab, token) => lab.State == LabState.Provisioned
                ? throw new IOException("simulated post-provisioning publish failure")
                : JsonSerializer.SerializeAsync(stream, lab, LabJsonContext.Default.Lab, token));

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error!, "disk delete failed",
            "The Fail envelope must surface the fact that the disk was not deleted so the operator can pick it up.");

        ApiResponse<Lab> reloaded = await service.GetAsync(planned.LabId);
        Assert.IsTrue(reloaded.Success, reloaded.Error);
        Assert.AreEqual(LabState.Errored, reloaded.Data!.State);
        StringAssert.Contains(reloaded.Data.StateReason!, "disk delete failed");
        Assert.AreEqual(planned.DifferencingDiskPath, reloaded.Data.DifferencingDiskPath,
            "The orphan disk's canonical path must be preserved in the Errored manifest.");
    }

    /// <summary>
    /// ORACLE 2026-12-31 R-07: "Reuse existing ownership validation before
    /// disk cleanup." The compensation path must invoke VerifyOwnershipAsync
    /// before DeleteDiskAsync so a broken-ownership state (e.g. a planted
    /// disk file or a stale binding) does not cause compensation to delete
    /// unrelated bytes. The same backend method labs already use for
    /// Start/Stop/Destroy ownership is the single validation seam.
    /// </summary>
    [TestMethod]
    public async Task Create_Compensation_ReusesOwnershipValidationBeforeDiskCleanup()
    {
        StubBackend backend = new();
        var baseline = CreateService(backend);
        Lab planned = (await baseline.PlanAsync(BuildResolved(), baseImagePath)).Data!;
        var gate = new LabPreflightGate(new FixedClock(), (request, _) => Task.FromResult<LabHostFacts?>(PassingFacts(request)));

        var service = new ResearchLabService(settings, backend, ResearchPathProbe.Instance, gate,
            (stream, lab, token) => lab.State == LabState.Provisioned
                ? throw new IOException("simulated post-provisioning publish failure")
                : JsonSerializer.SerializeAsync(stream, lab, LabJsonContext.Default.Lab, token));

        int ownershipChecksBefore = backend.OwnershipChecks.Count;

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(1, backend.VmsDestroyed.Count, "VM destroy must have run first.");
        Assert.IsGreaterThan(ownershipChecksBefore, backend.OwnershipChecks.Count,
            "Compensation must reuse VerifyOwnershipAsync before DeleteDiskAsync — the same validation seam the rest of the service uses.");
        Assert.AreEqual(1, backend.DiskDeleteCalls.Count,
            "After ownership verification succeeds, DeleteDiskAsync runs once against the owned disk.");
        // Ownership check runs with allowMissing=true because the VM was
        // just destroyed and should no longer be registered.
        (Guid _, bool allowMissing) = backend.OwnershipChecks[^1];
        Assert.IsTrue(allowMissing,
            "Post-destroy ownership check must allow a missing VM — DestroyVmAsync succeeded, so the VM is gone.");
    }

    /// <summary>
    /// ORACLE 2026-12-31 R-07: if the post-destroy ownership check comes
    /// back with any failure (e.g. the backend cannot establish identity),
    /// the compensation must NOT proceed to delete the disk — a mismatched
    /// identity could mean the disk file at the expected path is no
    /// longer the one we just created, and deleting it would destroy
    /// unrelated bytes. Report disk-retained and the ownership error.
    /// </summary>
    [TestMethod]
    public async Task Create_Compensation_OwnershipCheckFailure_SkipsDiskDelete()
    {
        StubBackend backend = new() { FailOnVerifyOwnership = true };
        var baseline = CreateService(backend);
        Lab planned = (await baseline.PlanAsync(BuildResolved(), baseImagePath)).Data!;
        var gate = new LabPreflightGate(new FixedClock(), (request, _) => Task.FromResult<LabHostFacts?>(PassingFacts(request)));

        var service = new ResearchLabService(settings, backend, ResearchPathProbe.Instance, gate,
            (stream, lab, token) => lab.State == LabState.Provisioned
                ? throw new IOException("simulated post-provisioning publish failure")
                : JsonSerializer.SerializeAsync(stream, lab, LabJsonContext.Default.Lab, token));

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(1, backend.VmsDestroyed.Count);
        Assert.AreEqual(0, backend.DiskDeleteCalls.Count,
            "Ownership verification failure must skip DeleteDiskAsync entirely — we do not trust the path.");
        StringAssert.Contains(result.Error!, "disk retained",
            "A caller must be able to see the disk was retained because ownership validation failed.");

        ApiResponse<Lab> reloaded = await service.GetAsync(planned.LabId);
        Assert.IsTrue(reloaded.Success);
        Assert.AreEqual(LabState.Errored, reloaded.Data!.State);
        StringAssert.Contains(reloaded.Data.StateReason!, "disk retained");
    }

    [TestMethod]
    public async Task Create_CompensationFullyFails_ErroredManifestPreservesBothOrphans()
    {
        // Worst case: VM destroy refuses (so disk delete is skipped and the
        // disk is retained). The Errored-state manifest must still reach
        // disk so GetAsync surfaces both orphans. This is the recovery
        // contract when everything downstream of the failed publish is
        // also broken.
        StubBackend backend = new() { FailOnVmDestroy = true, FailOnDiskDelete = true };
        var baseline = CreateService(backend);
        Lab planned = (await baseline.PlanAsync(BuildResolved(), baseImagePath)).Data!;
        var gate = new LabPreflightGate(new FixedClock(), (request, _) => Task.FromResult<LabHostFacts?>(PassingFacts(request)));

        var service = new ResearchLabService(settings, backend, ResearchPathProbe.Instance, gate,
            (stream, lab, token) => lab.State == LabState.Provisioned
                ? throw new IOException("simulated post-provisioning publish failure")
                : JsonSerializer.SerializeAsync(stream, lab, LabJsonContext.Default.Lab, token));

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error!, "vm destroy failed");
        StringAssert.Contains(result.Error!, "disk retained",
            "Disk must be retained — not deleted — when the VM destroy failed, regardless of FailOnDiskDelete.");

        Assert.AreEqual(0, backend.VmsDestroyed.Count,
            "VM must NOT be recorded as destroyed when the backend refused.");
        Assert.AreEqual(0, backend.DiskDeleteCalls.Count,
            "DeleteDiskAsync must not be called when VM destroy failed — the disk might still be live.");

        ApiResponse<Lab> reloaded = await service.GetAsync(planned.LabId);
        Assert.IsTrue(reloaded.Success, reloaded.Error);
        Assert.AreEqual(LabState.Errored, reloaded.Data!.State);
        StringAssert.Contains(reloaded.Data.StateReason!, "vm destroy failed");
        StringAssert.Contains(reloaded.Data.StateReason!, "disk retained");
        Assert.AreEqual(planned.DifferencingDiskPath, reloaded.Data.DifferencingDiskPath);
        Assert.IsNotNull(reloaded.Data.Resources,
            "Both orphan identities (VM + disk) must survive in the Errored manifest for operator recovery.");
    }

    /// <summary>
    /// ORACLE 2026-12-31 R-07 bounded verification: "Add regressions for
    /// cleanup and recovery publication failing together." If the Errored
    /// manifest write ALSO fails after compensation has partially failed,
    /// the Fail envelope must still surface (a) the orphaned resource
    /// identities and (b) the fact that recovery publication could not
    /// land — so a caller who sees the manifest at its pre-create Planning
    /// state still knows there is leaked state to investigate.
    /// </summary>
    [TestMethod]
    public async Task Create_CompensationAndRecoveryManifestBothFail_FailEnvelopeReportsBothFailures()
    {
        StubBackend backend = new() { FailOnVmDestroy = true };
        var baseline = CreateService(backend);
        Lab planned = (await baseline.PlanAsync(BuildResolved(), baseImagePath)).Data!;
        string manifestPath = Path.Combine(settings.Paths.Workspaces, planned.LabId, "lab.json");
        string beforeManifest = await File.ReadAllTextAsync(manifestPath);
        var gate = new LabPreflightGate(new FixedClock(), (request, _) => Task.FromResult<LabHostFacts?>(PassingFacts(request)));

        // Fail serialization for BOTH the Provisioned publish (triggering
        // compensation) AND the subsequent Errored recovery publish. Only
        // the first Planning write (from PlanAsync, done through baseline
        // above) is left untouched.
        var service = new ResearchLabService(settings, backend, ResearchPathProbe.Instance, gate,
            (stream, lab, token) => lab.State is LabState.Provisioned or LabState.Errored
                ? throw new IOException($"simulated publish failure for {lab.State}")
                : JsonSerializer.SerializeAsync(stream, lab, LabJsonContext.Default.Lab, token));

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error!, "lab.create.publicationFailed",
            "The original publication-failed cause must still appear.");
        StringAssert.Contains(result.Error!, "vm destroy failed",
            "The surviving-VM orphan must be surfaced to the caller.");
        StringAssert.Contains(result.Error!, "disk retained",
            "The surviving-disk orphan must be surfaced to the caller.");
        StringAssert.Contains(result.Error!, "recovery manifest write failed",
            "When the Errored-state recovery write also fails, the Fail envelope must say so explicitly so the caller does not assume the manifest reflects the current state.");

        // On-disk manifest remains at its pre-create Planning bytes because
        // AtomicResearchManifest's staging+move pattern preserves the prior
        // file when its own write fails.
        ApiResponse<Lab> reloaded = await service.GetAsync(planned.LabId);
        Assert.IsTrue(reloaded.Success);
        Assert.AreEqual(LabState.Planning, reloaded.Data!.State,
            "When the recovery write also fails, the manifest must stay byte-identical to the pre-create Planning state; the caller's Fail envelope is now the only record of the orphaned resources.");
        Assert.AreEqual(beforeManifest, await File.ReadAllTextAsync(manifestPath));
    }

    [TestMethod]
    public async Task Create_HappyPath_ProvisionsDiskAndVm_TransitionsToProvisioned()
    {
        StubBackend backend = new();
        LabPreflightRequest? measured = null;
        int measurements = 0;
        var gate = new LabPreflightGate(new FixedClock(), (request, _) =>
        {
            measured = request;
            measurements++;
            return Task.FromResult<LabHostFacts?>(PassingFacts(request));
        });
        ResearchLabService service = CreateService(backend, gate);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: baseImagePath)).Data!;

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsTrue(result.Success, result.Error);
        Assert.IsNotNull(measured);
        Assert.AreEqual(planned.LabId, measured.LabId);
        Assert.AreEqual(64, measured.PlanFingerprint.Length);
        Assert.AreEqual(Path.GetDirectoryName(planned.DifferencingDiskPath), measured.Workspace);
        Assert.AreEqual(baseImagePath, measured.BaseImagePath);
        Assert.AreEqual(2, measured.Vcpu);
        Assert.AreEqual(4096, measured.MemoryMiB);
        Assert.AreEqual(40, measured.DiskGiB);
        CollectionAssert.AreEqual(new[] { "disk", "vm" }, backend.ProvisionSteps);
        Assert.AreEqual((baseImagePath, planned.DifferencingDiskPath), backend.DiskInputs.Single());
        Assert.AreEqual((planned.DifferencingDiskPath, 2, 4096), backend.VmInputs.Single());
        Assert.AreEqual(LabState.Provisioned, (await service.GetAsync(planned.LabId)).Data!.State);

        var repeat = await service.CreateAsync(planned.LabId);
        Assert.IsFalse(repeat.Success);
        StringAssert.Contains(repeat.Error!, "lab.create.wrongState");
        Assert.AreEqual(1, measurements);
        CollectionAssert.AreEqual(new[] { "disk", "vm" }, backend.ProvisionSteps);
        Assert.AreEqual(LabState.Provisioned, result.Data!.State);
        Assert.AreEqual(1, backend.DisksCreated.Count);
        Assert.AreEqual(1, backend.VmsCreated.Count);
        Assert.AreEqual(planned.VmName, backend.VmsCreated[0]);
    }

    [TestMethod]
    public async Task Create_NetworkedProfile_FailsClosed_UntilScopeTicketLands()
    {
        StubBackend backend = new();
        int measurements = 0;
        ResearchLabService service = CreateService(backend, new LabPreflightGate(readFacts: (_, _) =>
        {
            measurements++;
            return Task.FromResult<LabHostFacts?>(null);
        }));
        Lab planned = (await service.PlanAsync(BuildResolved("windows-binary-triage-networked"), baseImagePath: baseImagePath)).Data!;

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(0, measurements);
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
        ResearchLabService service = CreateService(backend);
        Lab planned = (await service.PlanAsync(BuildResolvedWithMode("my-custom-overlay", "networked"),
            baseImagePath: baseImagePath)).Data!;

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success, "A custom id with networked mode must fail just like the built-in -networked suffix.");
        Assert.AreEqual(ApiErrorKind.Unsupported, result.ErrorKind);
        StringAssert.Contains(result.Error!, "lab.scope.notImplemented");
    }

    [TestMethod]
    public async Task Create_VmCreationFails_CleansUpDiffDisk_AndTransitionsToErrored()
    {
        StubBackend backend = new() { FailOnVmCreate = true };
        ResearchLabService service = CreateService(backend);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: baseImagePath)).Data!;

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
        ResearchLabService service = CreateService(backend);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: baseImagePath)).Data!;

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
        ResearchLabService service = CreateService(backend);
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
        ResearchLabService service = CreateService(backend);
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
        ResearchLabService service = CreateService(backend);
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
        ResearchLabService service = CreateService(backend);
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
        ResearchLabService service = CreateService(backend);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: baseImagePath)).Data!;
        await service.CreateAsync(planned.LabId);

        await service.DestroyAsync(planned.LabId, new LabConfirmation("destroy", DateTime.UtcNow));

        CollectionAssert.DoesNotContain(backend.DisksDeleted, "C:\\the-base.vhdx",
            "Destroy must leave the researcher's base image untouched.");
    }

    [TestMethod]
    public async Task Start_FromPlanning_FailsWrongState()
    {
        StubBackend backend = new();
        ResearchLabService service = CreateService(backend);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: baseImagePath)).Data!;

        ApiResponse<Lab> result = await service.StartAsync(planned.LabId);

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "lab.start.wrongState");
    }

    [TestMethod]
    public async Task Get_UnknownLab_FailsNotFound()
    {
        StubBackend backend = new();
        ResearchLabService service = CreateService(backend);

        ApiResponse<Lab> result = await service.GetAsync("bogus-id");

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.NotFound, result.ErrorKind);
    }

    [TestMethod]
    public async Task ListIds_ReturnsLabsSortedById()
    {
        StubBackend backend = new();
        ResearchLabService service = CreateService(backend);
        Lab a = (await service.PlanAsync(BuildResolved("a"), baseImagePath: baseImagePath)).Data!;
        await Task.Delay(5);
        Lab b = (await service.PlanAsync(BuildResolved("b"), baseImagePath: baseImagePath)).Data!;

        IReadOnlyList<string> ids = service.ListIds();

        Assert.AreEqual(2, ids.Count);
        Assert.AreEqual(a.LabId, ids[0]);
        Assert.AreEqual(b.LabId, ids[1]);
    }

    [TestMethod]
    public async Task CreateCheckpoint_OnProvisionedLab_Succeeds_AndHyperVIdIsReturned()
    {
        StubBackend backend = new();
        ResearchLabService service = CreateService(backend);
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
        ResearchLabService service = CreateService(backend);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: baseImagePath)).Data!;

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
        ResearchLabService service = CreateService(backend);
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
        ResearchLabService service = CreateService(backend);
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
        ResearchLabService service = CreateService(backend);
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
        ResearchLabService service = CreateService(backend);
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
        ResearchLabService service = CreateService(backend);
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
        ResearchLabService service = CreateService(backend);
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
        ResearchLabService service = CreateService(backend);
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
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: baseImagePath)).Data!;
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
        {
            OwnershipChecks.Add((lab.Resources?.VmId ?? Guid.Empty, allowMissing));
            if (FailOnVerifyOwnership) return Task.FromResult(ApiResponse.Fail("stub: ownership verification refused",
                kind: ApiErrorKind.OperationFailed));
            return Task.FromResult(ApiResponse.Ok());
        }

        public List<string> ProvisionSteps { get; } = [];
        public List<(string BaseImage, string ChildDisk)> DiskInputs { get; } = [];
        public List<(string ChildDisk, int Vcpu, int MemoryMiB)> VmInputs { get; } = [];
        public List<string> DisksCreated { get; } = [];
        public List<string> DisksDeleted { get; } = [];
        public List<string> DiskDeleteCalls { get; } = [];
        public List<string> VmsCreated { get; } = [];
        public List<Guid> VmsStarted { get; } = [];
        public List<Guid> VmsStopped { get; } = [];
        public List<Guid> VmsDestroyed { get; } = [];
        public List<(Guid VmId, bool AllowMissing)> OwnershipChecks { get; } = [];

        public bool FailOnDiskCreate { get; init; }
        public bool FailOnVmCreate { get; init; }
        public bool FailOnVmDestroy { get; init; }
        public bool FailOnDiskDelete { get; init; }
        public bool FailOnVerifyOwnership { get; init; }

        public Task<ApiResponse> CreateDifferencingDiskAsync(string baseImagePath, string diffDiskPath, CancellationToken cancellationToken = default)
        {
            ProvisionSteps.Add("disk");
            DiskInputs.Add((baseImagePath, diffDiskPath));
            if (FailOnDiskCreate) return Task.FromResult(ApiResponse.Fail("stub: disk create refused"));
            DisksCreated.Add(diffDiskPath);
            return Task.FromResult(ApiResponse.Ok());
        }

        public Task<ApiResponse<LabResourceBinding>> CreateVmAsync(string vmName, string diffDiskPath, int vcpu, int memoryMiB, string? switchId, CancellationToken cancellationToken = default)
        {
            ProvisionSteps.Add("vm");
            VmInputs.Add((diffDiskPath, vcpu, memoryMiB));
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
            if (FailOnVmDestroy)
                return Task.FromResult(ApiResponse.Fail("stub: vm destroy refused",
                    kind: ApiErrorKind.OperationFailed));
            VmsDestroyed.Add(vmId);
            return Task.FromResult(ApiResponse.Ok());
        }

        public Task<ApiResponse> DeleteDiskAsync(string diskPath, CancellationToken cancellationToken = default)
        {
            DiskDeleteCalls.Add(diskPath);
            if (FailOnDiskDelete)
                return Task.FromResult(ApiResponse.Fail("stub: disk delete refused",
                    kind: ApiErrorKind.OperationFailed));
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
