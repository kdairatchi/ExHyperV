using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// R-01: Canonical run/lab identity and ownership resolver.
///
/// These tests live at the Core service seam — they assert observable
/// behaviour through the public <see cref="ResearchIdentity"/> API and
/// through the Research services that must delegate to it (RunService,
/// EvidenceService, CompletionStore, LabService).
///
/// Tests use temporary roots and record filesystem probes at the production
/// path boundary.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ResearchIdentityTests
{
    private string tempRoot = string.Empty;
    private string probeDir = string.Empty;
    private string probeSentinel = string.Empty;
    private string baseImagesRoot = string.Empty;
    private string baseImageFixture = string.Empty;
    private ResearchSettings settings = ResearchSettings.Default;

    [TestInitialize]
    public void Setup()
    {
        tempRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-IdentityTests", Guid.NewGuid().ToString("N"));
        probeDir = Path.Combine(tempRoot, "probe-outside-research-root");
        Directory.CreateDirectory(probeDir);
        // Sentinel file a resolver violation could read or delete if the
        // guard were missing. Keep this file as the "outside" witness.
        probeSentinel = Path.Combine(probeDir, "secret.txt");
        File.WriteAllText(probeSentinel, "sentinel bytes — must survive every negative test.\n");

        baseImagesRoot = Path.Combine(tempRoot, "research", "base-images");
        Directory.CreateDirectory(baseImagesRoot);
        baseImageFixture = Path.Combine(baseImagesRoot, "base.vhdx");
        File.WriteAllText(baseImageFixture, "identity-test base image fixture");

        settings = ResearchSettings.Default with
        {
            Paths = PathConfig.Default with
            {
                Workspaces = Path.Combine(tempRoot, "research", "labs"),
                Evidence = Path.Combine(tempRoot, "research", "evidence"),
                BaseImages = baseImagesRoot,
            },
        };
        Directory.CreateDirectory(settings.Paths.Workspaces);
        Directory.CreateDirectory(settings.Paths.Evidence);
    }

    [TestCleanup]
    public void Teardown()
    {
        try { Directory.Delete(tempRoot, recursive: true); } catch { /* best-effort */ }
    }

    // ───── Slice 1 — resolver rejects path-traversal ids and doesn't touch disk ─────

    [TestMethod]
    [DataRow("..", DisplayName = "dot-dot alone")]
    [DataRow("../x", DisplayName = "forward traversal")]
    [DataRow("..\\x", DisplayName = "back traversal")]
    [DataRow("foo/../bar", DisplayName = "embedded traversal")]
    [DataRow("a/b", DisplayName = "forward separator")]
    [DataRow("a\\b", DisplayName = "back separator")]
    public void Resolver_RejectsRelativeTraversal_ForRunAndLab(string id)
    {
        ApiResponse<ResolvedResearchPath> run = ResearchIdentity.ResolveRun(settings, id);
        ApiResponse<ResolvedResearchPath> lab = ResearchIdentity.ResolveLab(settings, id);

        Assert.IsFalse(run.Success, $"ResolveRun should reject '{id}'.");
        Assert.AreEqual(ApiErrorKind.InvalidArgument, run.ErrorKind);
        Assert.IsFalse(lab.Success, $"ResolveLab should reject '{id}'.");
        Assert.AreEqual(ApiErrorKind.InvalidArgument, lab.ErrorKind);

        Assert.IsTrue(File.Exists(probeSentinel), "Sentinel outside the research root must be untouched.");
    }

    // ───── Slice 2 — resolver rejects rooted / UNC / drive forms ─────

    [TestMethod]
    [DataRow("C:\\attacker\\run", DisplayName = "drive-rooted windows path")]
    [DataRow("C:/attacker/run", DisplayName = "drive-rooted forward slashes")]
    [DataRow("/etc/passwd", DisplayName = "unix absolute")]
    [DataRow("\\\\server\\share\\run", DisplayName = "UNC")]
    [DataRow("\\\\?\\C:\\x\\run", DisplayName = "long-path prefix")]
    [DataRow("file:stream", DisplayName = "alternate data stream")]
    public void Resolver_RejectsAbsoluteAndUncAndAltStream_ForRunAndLab(string id)
    {
        ApiResponse<ResolvedResearchPath> run = ResearchIdentity.ResolveRun(settings, id);
        ApiResponse<ResolvedResearchPath> lab = ResearchIdentity.ResolveLab(settings, id);

        Assert.IsFalse(run.Success, $"ResolveRun should reject '{id}'.");
        Assert.AreEqual(ApiErrorKind.InvalidArgument, run.ErrorKind);
        Assert.IsFalse(lab.Success, $"ResolveLab should reject '{id}'.");
        Assert.AreEqual(ApiErrorKind.InvalidArgument, lab.ErrorKind);

        Assert.IsTrue(File.Exists(probeSentinel), "Sentinel must be untouched.");
    }

    // ───── Slice 3 — resolver accepts canonical UUID v7 and simple-form ids ─────

    [TestMethod]
    public void Resolver_AcceptsCanonicalUuidV7_ReturnsOwnedPath()
    {
        string id = Guid.CreateVersion7().ToString("D");

        ApiResponse<ResolvedResearchPath> run = ResearchIdentity.ResolveRun(settings, id);
        Assert.IsTrue(run.Success, run.Error);
        Assert.AreEqual(id, run.Data!.CanonicalId);
        string expected = Path.Combine(settings.Paths.Evidence, id);
        Assert.AreEqual(Path.GetFullPath(expected), run.Data.OwnedFolder);

        ApiResponse<ResolvedResearchPath> lab = ResearchIdentity.ResolveLab(settings, id);
        Assert.IsTrue(lab.Success, lab.Error);
        Assert.AreEqual(Path.GetFullPath(Path.Combine(settings.Paths.Workspaces, id)), lab.Data!.OwnedFolder);
    }

    [TestMethod]
    public void Resolver_AcceptsSimpleKebabId_ForBackwardCompatibility()
    {
        // Existing tests use "lab-a", "lab-x" etc. for lab references
        // stored inside Run.LabId. Preserve that surface.
        ApiResponse<ResolvedResearchPath> lab = ResearchIdentity.ResolveLab(settings, "lab-a");
        Assert.IsTrue(lab.Success, lab.Error);
        Assert.AreEqual("lab-a", lab.Data!.CanonicalId);
    }

    [TestMethod]
    [DataRow("LAB-A")]
    [DataRow("lab-a.")]
    [DataRow("lab-a\n")]
    [DataRow("nul")]
    [DataRow("com1.txt")]
    public void Resolver_RejectsWindowsFilenameAliases(string id)
    {
        Assert.AreEqual(ApiErrorKind.InvalidArgument, ResearchIdentity.ResolveRun(settings, id).ErrorKind);
        Assert.AreEqual(ApiErrorKind.InvalidArgument, ResearchIdentity.ResolveLab(settings, id).ErrorKind);
    }

    [TestMethod]
    public void Resolver_AcceptsCanonicalIdAtDriveRoot()
    {
        string root = Path.GetPathRoot(tempRoot)!;
        ResearchSettings atRoot = settings with { Paths = settings.Paths with { Evidence = root } };

        var resolved = ResearchIdentity.ResolveRun(atRoot, "run-a");

        Assert.IsTrue(resolved.Success, resolved.Error);
        Assert.AreEqual(Path.Combine(root, "run-a"), resolved.Data!.OwnedFolder);
    }

    // ───── Slice 4 — manifest identity-mismatch returns NotFound (not Mismatch) ─────

    [TestMethod]
    public async Task RunService_RejectsIdentityMismatch_WhenManifestEmbedsDifferentRunId()
    {
        // Plant a run.json whose RunId field doesn't match the folder it
        // lives in. An unguarded GetAsync would hydrate it; the guard must
        // refuse with NotFound so planted manifests cannot be enumerated.
        // Build the planted manifest via the production serializer so the
        // fixture survives schema evolution of the Run record.
        ResearchRunService service = new(settings);
        Run original = (await service.PlanAsync(BuildMinimalResolvedProfile(), labId: "lab-a")).Data!;
        Run wrongIdentity = original with { RunId = Guid.CreateVersion7().ToString("D") };
        string manifest = Path.Combine(settings.Paths.Evidence, original.RunId, "run.json");
        File.WriteAllText(manifest, JsonSerializer.Serialize(wrongIdentity, RunJsonContext.Default.Run));

        ApiResponse<Run> loaded = await service.GetAsync(original.RunId);

        Assert.IsFalse(loaded.Success, "Planted manifest must not hydrate.");
        Assert.AreEqual(ApiErrorKind.NotFound, loaded.ErrorKind,
            "Mismatches must surface as NotFound so attackers cannot enumerate planted manifests.");
        StringAssert.Contains(loaded.Error!, "run.identity.mismatch");
    }

    [TestMethod]
    public async Task LabService_RejectsIdentityMismatch_WhenManifestEmbedsDifferentLabId()
    {
        // Production serializer round-trip so the fixture never drifts from
        // the Lab record's shape. Only the LabId field is mutated to a
        // mismatched value.
        ResearchLabService service = new(settings, new StubLabHyperVBackend());
        Lab original = (await service.PlanAsync(BuildMinimalResolvedProfile(), baseImagePath: baseImageFixture)).Data!;
        Lab wrongIdentity = original with { LabId = Guid.CreateVersion7().ToString("D") };
        string manifest = Path.Combine(settings.Paths.Workspaces, original.LabId, "lab.json");
        File.WriteAllText(manifest, JsonSerializer.Serialize(wrongIdentity, LabJsonContext.Default.Lab));

        ApiResponse<Lab> loaded = await service.GetAsync(original.LabId);

        Assert.IsFalse(loaded.Success, "Planted manifest must not hydrate.");
        Assert.AreEqual(ApiErrorKind.NotFound, loaded.ErrorKind);
        StringAssert.Contains(loaded.Error!, "lab.identity.mismatch");
    }

    [TestMethod]
    public async Task CompletionStore_RejectsPayloadWhoseRunIdDiffersFromOwnedFolder()
    {
        // The canonical run id and the id embedded in the payload disagree.
        // SaveAsync must refuse before writing; GetAsync must refuse on
        // load, so a hand-planted completion.json whose RunId was tampered
        // with cannot hydrate.
        string canonicalId = "run-canonical";
        string plantedId = "run-planted";
        ResearchCompletionStore completions = new(settings);

        ApiResponse save = await completions.SaveAsync(canonicalId,
            new ResearchRunCompletion(plantedId, RunState.Completed, []));

        Assert.IsFalse(save.Success, "Mismatched completion.RunId must not persist.");
        Assert.AreEqual(ApiErrorKind.InvalidArgument, save.ErrorKind);
        StringAssert.Contains(save.Error!, "completion.identity.mismatch");

        // Plant the mismatched record directly via the production
        // serializer so the fixture survives schema evolution of the
        // ResearchRunCompletion record.
        string folder = Path.Combine(settings.Paths.Evidence, canonicalId);
        Directory.CreateDirectory(folder);
        ResearchRunCompletion planted = new(plantedId, RunState.Completed, []);
        File.WriteAllText(Path.Combine(folder, "completion.json"),
            JsonSerializer.Serialize(planted, CompletionJsonContext.Default.ResearchRunCompletion));

        ApiResponse<ResearchRunCompletion> load = await completions.GetAsync(canonicalId);
        Assert.IsFalse(load.Success, "Planted completion must not hydrate.");
        Assert.AreEqual(ApiErrorKind.NotFound, load.ErrorKind);
        StringAssert.Contains(load.Error!, "completion.identity.mismatch");
    }

    [TestMethod]
    public async Task ListsOnlyReadableRecordsOwnedByCanonicalIds()
    {
        ResearchRunService runs = new(settings);
        ResearchLabService labs = new(settings, new StubLabHyperVBackend());
        var profile = BuildMinimalResolvedProfile();
        Run run = (await runs.PlanAsync(profile, "lab-a")).Data!;
        Lab lab = (await labs.PlanAsync(profile, baseImageFixture)).Data!;
        WriteFixture(settings.Paths.Evidence, "other-run", "run.json",
            JsonSerializer.Serialize(run, RunJsonContext.Default.Run));
        WriteFixture(settings.Paths.Workspaces, "other-lab", "lab.json",
            JsonSerializer.Serialize(lab, LabJsonContext.Default.Lab));
        WriteFixture(settings.Paths.Evidence, "MIXED-ID", "run.json",
            JsonSerializer.Serialize(run with { RunId = "MIXED-ID" }, RunJsonContext.Default.Run));
        WriteFixture(settings.Paths.Workspaces, "broken-lab", "lab.json", "{");

        CollectionAssert.AreEqual(new[] { run.RunId }, runs.ListRunIds().ToArray());
        CollectionAssert.AreEqual(new[] { lab.LabId }, labs.ListIds().ToArray());
    }

    [TestMethod]
    public async Task LegacyProvisionedLabCannotStartByNameAlone()
    {
        ResearchLabService labs = new(settings, new StubLabHyperVBackend());
        Lab lab = (await labs.PlanAsync(BuildMinimalResolvedProfile(), baseImageFixture)).Data!;
        WriteFixture(settings.Paths.Workspaces, lab.LabId, "lab.json",
            JsonSerializer.Serialize(lab with { State = LabState.Provisioned }, LabJsonContext.Default.Lab));

        Assert.IsTrue((await labs.GetAsync(lab.LabId)).Success);
        var started = await labs.StartAsync(lab.LabId);
        Assert.AreEqual(ApiErrorKind.NotFound, started.ErrorKind);
        StringAssert.Contains(started.Error!, "lab.resource.identityMismatch");
    }

    [TestMethod]
    public async Task LiveOwnershipCheckRejectsADifferentDiskAtTheBoundPath()
    {
        ResearchLabService labs = new(settings, new StubLabHyperVBackend());
        Lab lab = (await labs.PlanAsync(BuildMinimalResolvedProfile(), baseImageFixture)).Data!;
        File.WriteAllText(lab.DifferencingDiskPath, "original disk fixture");
        string boundIdentity = HostDiskResource.Image(lab.DifferencingDiskPath);
        string replacement = lab.DifferencingDiskPath + ".fixture";
        File.WriteAllText(replacement, "different disk fixture");
        File.Move(replacement, lab.DifferencingDiskPath, overwrite: true);
        lab = lab with { Resources = new(Guid.NewGuid(), boundIdentity) };

        var ownership = await new DefaultLabHyperVBackend().VerifyOwnershipAsync(lab, allowMissing: false);

        Assert.AreEqual(ApiErrorKind.NotFound, ownership.ErrorKind);
        StringAssert.Contains(ownership.Error!, "lab.resource.identityMismatch");
    }

    [TestMethod]
    public async Task LiveOwnershipCheckRequiresTheBoundVmInItsOwnedHome()
    {
        ResearchLabService labs = new(settings, new StubLabHyperVBackend());
        Lab lab = (await labs.PlanAsync(BuildMinimalResolvedProfile(), baseImageFixture)).Data!;
        File.WriteAllText(lab.DifferencingDiskPath, "disk fixture");
        Guid vmId = Guid.NewGuid();
        lab = lab with { Resources = new(vmId, HostDiskResource.Image(lab.DifferencingDiskPath)) };
        string home = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(lab.DifferencingDiskPath)!, lab.VmName)).FullName;
        var backend = new DefaultLabHyperVBackend(id => Task.FromResult(id == vmId
            ? ApiResponse<string>.Ok(home)
            : ApiResponse<string>.Empty()));

        var accepted = await backend.VerifyOwnershipAsync(lab, allowMissing: false);
        Assert.IsTrue(accepted.Success, accepted.Error);
        var wrongGuid = await backend.VerifyOwnershipAsync(
            lab with { Resources = lab.Resources with { VmId = Guid.NewGuid() } }, allowMissing: false);
        Assert.AreEqual(ApiErrorKind.NotFound, wrongGuid.ErrorKind);
        var wrongHome = await backend.VerifyOwnershipAsync(lab with { VmName = lab.VmName + "-other" }, allowMissing: false);
        Assert.AreEqual(ApiErrorKind.NotFound, wrongHome.ErrorKind);
        var alias = new DefaultLabHyperVBackend(_ => Task.FromResult(ApiResponse<string>.Ok(home.ToUpperInvariant())));
        var nonCanonicalHome = await alias.VerifyOwnershipAsync(lab, allowMissing: false);
        Assert.AreEqual(ApiErrorKind.NotFound, nonCanonicalHome.ErrorKind);
    }

    private static void WriteFixture(string root, string id, string name, string contents)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, id)).FullName;
        File.WriteAllText(Path.Combine(folder, name), contents);
    }

    [TestMethod]
    [DataRow("\\\\research-storage\\evidence\\")]
    [DataRow("\\\\?\\UNC\\research-storage\\evidence\\")]
    public void UncShareIsAnAnchorAndOnlyItsDescendantsAreProbed(string anchor)
    {
        string workspace = Path.Combine(anchor, "lab-a");
        string manifest = Path.Combine(workspace, "lab.json");
        var probe = new RecordingPathProbe
        {
            Read = path => path == workspace ? FileAttributes.Directory : FileAttributes.Normal,
        };

        Assert.AreEqual(FileAttributes.Directory, ResearchPathProbe.Inspect(probe, anchor));
        Assert.AreEqual(0, probe.Paths.Count);
        Assert.AreEqual(FileAttributes.Normal, ResearchPathProbe.Inspect(probe, manifest));
        CollectionAssert.AreEqual(new[] { workspace, manifest }, probe.Paths.ToArray());
    }

    // ───── Slice 5 — every service call site is guarded (rejection before FS) ─────

    [TestMethod]
    public async Task EveryServiceCallSite_ForwardsThroughResolver_AndRejectsMaliciousId()
    {
        // Values chosen to all fall into the "InvalidArgument" branch.
        const string malicious = "..\\..\\x";

        RecordingPathProbe probe = new();
        ResearchRunService runs = new(settings, probe);
        ResearchCompletionStore completions = new(settings, probe);
        ResearchLabService labs = new(settings, new StubLabHyperVBackend(), probe);
        // Build an evidence service with the real writer / verifier.
        ResearchEvidenceService evidence = new(
            runs, completions,
            new ResearchEvidenceBundleWriter(),
            new ResearchEvidenceVerifier(),
            settings, probe);

        ApiResponse<Run> runGet = await runs.GetAsync(malicious);
        ApiResponse<Run> runStart = await runs.StartAsync(malicious);
        ApiResponse<Run> runCancel = await runs.CancelAsync(malicious);
        ApiResponse<Run> runAck = await runs.AddConfirmationAsync(malicious, key: "k");
        ApiResponse completionSave = await completions.SaveAsync(malicious,
            new ResearchRunCompletion(malicious, RunState.Completed, []));
        ApiResponse<ResearchRunCompletion> completionGet = await completions.GetAsync(malicious);
        ApiResponse<Lab> labGet = await labs.GetAsync(malicious);
        ApiResponse<Lab> labDestroy = await labs.DestroyAsync(malicious, new("destroy", DateTime.UtcNow));
        ApiResponse<FinalizationReceipt> finalize = await evidence.FinalizeAsync(malicious);
        ApiResponse<BundleVerificationResult> verify = await evidence.VerifyAsync(malicious);

        foreach ((string name, bool success, ApiErrorKind kind) in new[]
        {
            ("runs.GetAsync", runGet.Success, runGet.ErrorKind),
            ("runs.StartAsync", runStart.Success, runStart.ErrorKind),
            ("runs.CancelAsync", runCancel.Success, runCancel.ErrorKind),
            ("runs.AddConfirmationAsync", runAck.Success, runAck.ErrorKind),
            ("completions.SaveAsync", completionSave.Success, completionSave.ErrorKind),
            ("completions.GetAsync", completionGet.Success, completionGet.ErrorKind),
            ("labs.GetAsync", labGet.Success, labGet.ErrorKind),
            ("labs.DestroyAsync", labDestroy.Success, labDestroy.ErrorKind),
            ("evidence.FinalizeAsync", finalize.Success, finalize.ErrorKind),
            ("evidence.VerifyAsync", verify.Success, verify.ErrorKind),
        })
        {
            Assert.IsFalse(success, $"{name} must refuse the malicious id.");
            Assert.AreEqual(ApiErrorKind.InvalidArgument, kind, $"{name} must flag the id, not fall through.");
        }

        Assert.AreEqual(0, probe.Paths.Count, "Invalid identifiers must be refused before probing any path.");
        Assert.IsTrue(File.Exists(probeSentinel), "Sentinel must still be present.");
        Assert.IsFalse(Directory.EnumerateFileSystemEntries(settings.Paths.Evidence).Any(),
            "No evidence directory entry must be created for a malicious id.");
        Assert.IsFalse(Directory.EnumerateFileSystemEntries(settings.Paths.Workspaces).Any(),
            "No workspace directory entry must be created for a malicious id.");
    }

    [TestMethod]
    public async Task LabLookupStopsAtAnUnownedWorkspaceComponent()
    {
        string labId = "lab-fixture";
        string workspace = Directory.CreateDirectory(Path.Combine(settings.Paths.Workspaces, labId)).FullName;
        RecordingPathProbe probe = new() { ReparsePath = workspace };
        ResearchLabService labs = new(settings, new StubLabHyperVBackend(), probe);

        var result = await labs.DestroyAsync(labId, new("destroy", DateTime.UtcNow));

        Assert.AreEqual(ApiErrorKind.AccessDenied, result.ErrorKind);
        Assert.AreEqual(workspace, probe.Paths.Last(), "The lab manifest must remain unopened past a rejected ancestor.");
    }

    private sealed class RecordingPathProbe : IResearchPathProbe
    {
        internal System.Collections.Generic.List<string> Paths { get; } = [];
        internal string? ReparsePath { get; init; }
        internal Func<string, FileAttributes?>? Read { get; init; }

        public FileAttributes? ReadAttributes(string path)
        {
            Paths.Add(path);
            if (Read is not null) return Read(path);
            return string.Equals(path, ReparsePath, StringComparison.Ordinal)
                ? FileAttributes.Directory | FileAttributes.ReparsePoint
                : ResearchPathProbe.Instance.ReadAttributes(path);
        }
    }

    // ───── Slice 6 — negative control: a legitimate round-trip still works ─────

    [TestMethod]
    public async Task LegitimateRoundTrip_RunPlanGetCancel_StillWorks()
    {
        ResearchRunService runs = new(settings);
        ResolvedProfile resolved = BuildMinimalResolvedProfile();

        ApiResponse<Run> planned = await runs.PlanAsync(resolved, labId: "lab-a");
        Assert.IsTrue(planned.Success, planned.Error);

        ApiResponse<Run> fetched = await runs.GetAsync(planned.Data!.RunId);
        Assert.IsTrue(fetched.Success, fetched.Error);

        ApiResponse<Run> cancelled = await runs.CancelAsync(planned.Data.RunId, "end-of-day");
        Assert.IsTrue(cancelled.Success, cancelled.Error);
        Assert.AreEqual(RunState.Cancelled, cancelled.Data!.State);
    }

    private static ResolvedProfile BuildMinimalResolvedProfile()
    {
        Profile profile = new()
        {
            SchemaVersion = "0.1.0",
            Id = "identity-fixture",
            Revision = 1,
            Name = "Identity Fixture",
            OsFamily = "windows",
            Isolation = new ProfileIsolation { Mode = "offline", ScopeRequired = false },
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
        return new ResolvedProfile(profile, Sha256: new string('a', 64), ExtendsChain: ["identity-fixture"]);
    }
}

// Minimal backend stub for identity-guard tests. The guard rejects before
// any backend call, so these methods never actually run.
file sealed class StubLabHyperVBackend : ILabHyperVBackend
{
    public Task<ApiResponse> VerifyOwnershipAsync(Lab lab, bool allowMissing, System.Threading.CancellationToken cancellationToken = default)
        => Task.FromResult(ApiResponse.Ok());

    public Task<ApiResponse> CreateDifferencingDiskAsync(string b, string d, System.Threading.CancellationToken ct = default) => Task.FromResult(ApiResponse.Ok());
    public Task<ApiResponse<LabResourceBinding>> CreateVmAsync(string vm, string d, int v, int m, string? s, System.Threading.CancellationToken ct = default) => Task.FromResult(ApiResponse<LabResourceBinding>.Ok(new(Guid.NewGuid(), "fixture-disk")));
    public Task<ApiResponse> StartVmAsync(Guid vmId, System.Threading.CancellationToken ct = default) => Task.FromResult(ApiResponse.Ok());
    public Task<ApiResponse> StopVmAsync(Guid vmId, System.Threading.CancellationToken ct = default) => Task.FromResult(ApiResponse.Ok());
    public Task<ApiResponse> DestroyVmAsync(Guid vmId, System.Threading.CancellationToken ct = default) => Task.FromResult(ApiResponse.Ok());
    public Task<ApiResponse> DeleteDiskAsync(string p, System.Threading.CancellationToken ct = default) => Task.FromResult(ApiResponse.Ok());
    public Task<ApiResponse<Guid>> CreateCheckpointAsync(Guid vmId, string n, LabCheckpointKind k, System.Threading.CancellationToken ct = default) => Task.FromResult(ApiResponse<Guid>.Ok(Guid.NewGuid()));
    public Task<ApiResponse<System.Collections.Generic.IReadOnlyList<BackendCheckpoint>>> ListCheckpointsAsync(Guid vmId, System.Threading.CancellationToken ct = default) => Task.FromResult(ApiResponse<System.Collections.Generic.IReadOnlyList<BackendCheckpoint>>.Ok([]));
    public Task<ApiResponse> RestoreCheckpointAsync(Guid vmId, Guid id, System.Threading.CancellationToken ct = default) => Task.FromResult(ApiResponse.Ok());
    public Task<ApiResponse> DeleteCheckpointAsync(Guid vmId, Guid id, System.Threading.CancellationToken ct = default) => Task.FromResult(ApiResponse.Ok());
}
