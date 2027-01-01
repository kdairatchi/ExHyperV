using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// R-05 regressions. Plan-time bounding of the researcher-supplied base
/// image to a configured root (or an approved alternative root), with
/// canonicalization, extension check, reparse-point refusal, and a
/// plan-time header+size SHA-256 re-verified at create time so a
/// mid-flight swap of the parent VHDX fails closed.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ResearchBaseImageBindingTests
{
    private string root = string.Empty;
    private string workspaceRoot = string.Empty;
    private string evidenceRoot = string.Empty;
    private string baseImagesRoot = string.Empty;
    private string baseImagePath = string.Empty;
    private ResearchSettings settings = ResearchSettings.Default;
    private static readonly DateTimeOffset MeasurementTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [TestInitialize]
    public void CreateIsolatedRoots()
    {
        root = Path.Combine(Path.GetTempPath(), "ExHyperV-R05", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        baseImagesRoot = Path.Combine(root, "base-images");
        Directory.CreateDirectory(baseImagesRoot);
        workspaceRoot = Path.Combine(root, "labs");
        evidenceRoot = Path.Combine(root, "evidence");
        baseImagePath = Path.Combine(baseImagesRoot, "win11-triage.vhdx");
        File.WriteAllText(baseImagePath, "fake vhdx header bytes for r-05 tests");
        settings = ResearchSettings.Default with
        {
            Paths = PathConfig.Default with
            {
                Workspaces = workspaceRoot,
                Evidence = evidenceRoot,
                BaseImages = baseImagesRoot,
            },
        };
    }

    [TestCleanup]
    public void RemoveIsolatedRoots()
    {
        try { Directory.Delete(root, recursive: true); } catch { /* best-effort */ }
    }

    [TestMethod]
    public async Task Plan_RejectsBaseImageOutsideConfiguredRoot()
    {
        string stray = Path.Combine(root, "stray.vhdx");
        File.WriteAllText(stray, "outside-of-configured-root");
        StubBackend backend = new();
        ResearchLabService service = CreateService(backend);

        ApiResponse<Lab> result = await service.PlanAsync(BuildResolved(), baseImagePath: stray);

        Assert.IsFalse(result.Success, "A base image outside Paths.BaseImages must be refused at plan time.");
        StringAssert.Contains(result.Error!, "lab.baseImagePath.outsideApprovedRoot");
        Assert.AreEqual(ApiErrorKind.InvalidArgument, result.ErrorKind);
    }

    [TestMethod]
    public async Task Plan_RejectsBaseImageUnderWorkspacesRoot()
    {
        Directory.CreateDirectory(workspaceRoot);
        string strayInsideWorkspace = Path.Combine(workspaceRoot, "other-lab.vhdx");
        File.WriteAllText(strayInsideWorkspace, "another lab's disk");
        settings = settings with
        {
            Paths = settings.Paths with { BaseImages = workspaceRoot },
        };
        StubBackend backend = new();
        ResearchLabService service = CreateService(backend);

        ApiResponse<Lab> result = await service.PlanAsync(BuildResolved(), baseImagePath: strayInsideWorkspace);

        Assert.IsFalse(result.Success,
            "A base image under Paths.Workspaces must be refused even if it also sits under BaseImages — workspace descendants are another lab's disposable disks.");
        StringAssert.Contains(result.Error!, "lab.baseImagePath.insideWorkspaces");
        Assert.AreEqual(ApiErrorKind.InvalidArgument, result.ErrorKind);
    }

    [TestMethod]
    public async Task Plan_RejectsBaseImageWithWrongExtension()
    {
        string iso = Path.Combine(baseImagesRoot, "os.iso");
        File.WriteAllText(iso, "iso bytes");
        StubBackend backend = new();
        ResearchLabService service = CreateService(backend);

        ApiResponse<Lab> result = await service.PlanAsync(BuildResolved(), baseImagePath: iso);

        Assert.IsFalse(result.Success, "A non-.vhdx file must be refused.");
        StringAssert.Contains(result.Error!, "lab.baseImagePath.unsupportedExtension");
        Assert.AreEqual(ApiErrorKind.InvalidArgument, result.ErrorKind);
    }

    [TestMethod]
    public async Task Plan_RejectsBaseImageThatIsAReparsePoint()
    {
        // A junction/symlink inside BaseImages pointing to an external
        // file is a vector for escaping the configured root.
        string outsideTarget = Path.Combine(root, "outside-target.vhdx");
        File.WriteAllText(outsideTarget, "external vhdx bytes");
        string linkPath = Path.Combine(baseImagesRoot, "linked.vhdx");
        try
        {
            File.CreateSymbolicLink(linkPath, outsideTarget);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            Assert.Inconclusive("Developer symlink mode required to exercise this test.");
            return;
        }

        StubBackend backend = new();
        ResearchLabService service = CreateService(backend);

        ApiResponse<Lab> result = await service.PlanAsync(BuildResolved(), baseImagePath: linkPath);

        Assert.IsFalse(result.Success,
            "A reparse-point file inside BaseImages must be refused — it can escape the configured root.");
        StringAssert.Contains(result.Error!, "lab.baseImagePath.reparsePoint");
        Assert.AreEqual(ApiErrorKind.InvalidArgument, result.ErrorKind);
    }

    [TestMethod]
    public async Task Create_FailsClosed_WhenPinnedBaseImageHashMismatchAtCreateTime()
    {
        StubBackend backend = new();
        ResearchLabService service = CreateService(backend);

        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: baseImagePath)).Data!;
        Assert.IsNotNull(planned.BaseImageBoundHash,
            "Plan must pin a header+size SHA-256 of the base image.");

        // Mutate the base image after plan but before create.
        File.WriteAllText(baseImagePath, "mutated contents — different bytes than at plan time");

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success,
            "Create must fail closed when the base image header+size hash differs from the value pinned at plan time.");
        StringAssert.Contains(result.Error!, "lab.baseImage.hashMismatch");
        Assert.AreEqual(0, backend.DisksCreated.Count,
            "No differencing disk should be created when the pinned hash no longer matches.");
    }

    [TestMethod]
    public async Task Plan_AcceptsApprovedAlternativeBaseImagesRoot_WhenConfigured()
    {
        // Non-regressive support for researcher-supplied alternatives:
        // a file under a configured ApprovedAlternativeBaseImages root
        // is accepted without relaxing the other gates.
        string altRoot = Path.Combine(root, "alt-images");
        Directory.CreateDirectory(altRoot);
        string altImage = Path.Combine(altRoot, "alt.vhdx");
        File.WriteAllText(altImage, "alt vhdx bytes");
        settings = settings with
        {
            Paths = settings.Paths with { ApprovedAlternativeBaseImages = altRoot },
        };

        StubBackend backend = new();
        ResearchLabService service = CreateService(backend);

        ApiResponse<Lab> result = await service.PlanAsync(BuildResolved(), baseImagePath: altImage);

        Assert.IsTrue(result.Success, result.Error);
        Assert.IsNotNull(result.Data!.BaseImageBoundHash);
    }

    /// <summary>
    /// ORACLE R-05 P0: an ordinary file beneath a symlinked ancestor must
    /// be refused. The previous leaf-only check would pass it because
    /// the file itself is not a reparse point, even though its resolved
    /// parent escapes the configured root.
    /// </summary>
    [TestMethod]
    public async Task Plan_RejectsBaseImageUnderLinkedAncestorDirectory()
    {
        // Create an external directory with a .vhdx file in it, then a
        // symlinked directory inside BaseImages that points to the
        // external dir. The leaf (.vhdx) is an ordinary file; the
        // ancestor is the reparse point.
        string externalDir = Path.Combine(root, "external-images");
        Directory.CreateDirectory(externalDir);
        string leafImage = Path.Combine(externalDir, "escaped.vhdx");
        File.WriteAllText(leafImage, "external vhdx bytes behind a linked ancestor");

        string linkedDir = Path.Combine(baseImagesRoot, "linked-ancestor");
        try
        {
            Directory.CreateSymbolicLink(linkedDir, externalDir);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            Assert.Inconclusive("Developer symlink mode required to exercise this test.");
            return;
        }

        string candidate = Path.Combine(linkedDir, "escaped.vhdx");
        StubBackend backend = new();
        ResearchLabService service = CreateService(backend);

        ApiResponse<Lab> result = await service.PlanAsync(BuildResolved(), baseImagePath: candidate);

        Assert.IsFalse(result.Success,
            "A base image whose resolved path traverses a symlinked ancestor inside BaseImages must be refused — the leaf's attributes alone are insufficient.");
        StringAssert.Contains(result.Error!, "lab.baseImagePath.reparsePoint");
        Assert.AreEqual(ApiErrorKind.InvalidArgument, result.ErrorKind);
    }

    /// <summary>
    /// ORACLE R-05 P0: a lab manifest that lacks a pinned base-image
    /// bound hash (legacy / externally-written) must be refused at
    /// Create with zero backend calls. The previous code silently
    /// bypassed the identity check, letting an unbound plan reach
    /// provisioning.
    /// </summary>
    [TestMethod]
    public async Task Create_RefusesUnboundPlan_WithZeroBackendCalls()
    {
        StubBackend backend = new();
        ResearchLabService service = CreateService(backend);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: baseImagePath)).Data!;

        // Strip the bound hash and rewrite the manifest directly — this
        // simulates a pre-R-05 manifest or an external write. The public
        // surface has no way to produce an unbound plan, so we poke the
        // manifest on disk.
        string manifestPath = ResearchIdentity.ResolveLab(settings, planned.LabId).Data!.OwnedFolder;
        manifestPath = Path.Combine(manifestPath, ResearchLabService.ManifestFileName);
        string json = File.ReadAllText(manifestPath);
        System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(json);
        System.Text.Json.Nodes.JsonObject node = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(json)!;
        node.Remove("baseImageBoundHash");
        File.WriteAllText(manifestPath, node.ToJsonString());

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success,
            "An unbound plan (no BaseImageBoundHash) must fail closed at Create — not silently proceed without the identity check.");
        StringAssert.Contains(result.Error!, "lab.baseImage.boundHash.required");
        Assert.AreEqual(ApiErrorKind.InvalidState, result.ErrorKind);
        Assert.AreEqual(0, backend.DisksCreated.Count,
            "No differencing disk may be created when the plan lacks a bound hash.");
    }

    /// <summary>
    /// ORACLE R-05 P0: the approved-root check must re-run at Create
    /// time so a base image that moved outside the approved roots
    /// between plan and create is refused before any backend call.
    /// The reject must come BEFORE the preflight reads the file, so
    /// the failure mode is "outsideApprovedRoot", not a preflight
    /// readability probe that leaks bytes from the retargeted file.
    /// </summary>
    [TestMethod]
    public async Task Create_RechecksApprovedRootAndRefuses_WhenBaseImageNoLongerUnderApprovedRoot()
    {
        StubBackend backend = new();
        ResearchLabService service = CreateService(backend);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: baseImagePath)).Data!;

        // Move the base image out of BaseImages and update the manifest
        // to point at the relocated file. This simulates the approved-
        // root contract being violated between plan and create.
        string strayDir = Path.Combine(root, "relocated");
        Directory.CreateDirectory(strayDir);
        string strayPath = Path.Combine(strayDir, "win11-triage.vhdx");
        File.Move(baseImagePath, strayPath);

        string manifestPath = ResearchIdentity.ResolveLab(settings, planned.LabId).Data!.OwnedFolder;
        manifestPath = Path.Combine(manifestPath, ResearchLabService.ManifestFileName);
        string json = File.ReadAllText(manifestPath);
        System.Text.Json.Nodes.JsonObject node = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(json)!;
        node["baseImagePath"] = strayPath;
        File.WriteAllText(manifestPath, node.ToJsonString());

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success,
            "A base image that no longer sits under any approved root must be refused at Create.");
        StringAssert.Contains(result.Error!, "lab.baseImagePath.outsideApprovedRoot");
        Assert.AreEqual(ApiErrorKind.InvalidArgument, result.ErrorKind);
        Assert.AreEqual(0, backend.DisksCreated.Count,
            "No disk may be created when approved-root revalidation refuses the retargeted base image.");
    }

    /// <summary>
    /// ORACLE R-05 closure: a lab manifest that persists a noncanonical
    /// base image path (dot segments, traversal, or any form that is not
    /// byte-identical to <c>Path.GetFullPath</c> of itself) must be
    /// refused at Create. Plan always writes the canonical form, so a
    /// noncanonical persisted value indicates a tampered or externally-
    /// written manifest. The check runs BEFORE preflight reads the file,
    /// before hashing, and before provisioning — the same canonical
    /// value that passed the bounds check is the one used downstream.
    /// </summary>
    [TestMethod]
    public async Task Create_RefusesNoncanonicalPersistedBaseImagePath()
    {
        StubBackend backend = new();
        ResearchLabService service = CreateService(backend);
        Lab planned = (await service.PlanAsync(BuildResolved(), baseImagePath: baseImagePath)).Data!;

        // Rewrite the manifest's baseImagePath to a noncanonical form
        // that normalises to the same file but is not byte-identical to
        // its own Path.GetFullPath. The only way to produce this is to
        // bypass the Plan API, which is what a tampered manifest does.
        string manifestPath = ResearchIdentity.ResolveLab(settings, planned.LabId).Data!.OwnedFolder;
        manifestPath = Path.Combine(manifestPath, ResearchLabService.ManifestFileName);
        string json = File.ReadAllText(manifestPath);
        System.Text.Json.Nodes.JsonObject node = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(json)!;
        string leaf = Path.GetFileName(baseImagePath);
        string baseDir = Path.GetDirectoryName(baseImagePath)!;
        string parentOfBase = Path.GetDirectoryName(baseDir)!;
        string leafOfBase = Path.GetFileName(baseDir);
        string noncanonical = Path.Combine(parentOfBase, leafOfBase, "..", leafOfBase, leaf);
        Assert.AreNotEqual(noncanonical, Path.GetFullPath(noncanonical),
            "Fixture precondition: noncanonical must differ from its canonical form.");
        node["baseImagePath"] = noncanonical;
        File.WriteAllText(manifestPath, node.ToJsonString());

        ApiResponse<Lab> result = await service.CreateAsync(planned.LabId);

        Assert.IsFalse(result.Success,
            "A noncanonical persisted base image path must be refused — Plan only ever writes canonical.");
        StringAssert.Contains(result.Error!, "lab.baseImagePath.notCanonical");
        Assert.AreEqual(ApiErrorKind.InvalidArgument, result.ErrorKind);
        Assert.AreEqual(0, backend.DisksCreated.Count,
            "No disk may be created when the persisted path is not in canonical form.");
    }

    private ResearchLabService CreateService(StubBackend backend) =>
        new(settings, backend, ResearchPathProbe.Instance,
            new LabPreflightGate(new FixedClock(), (request, _) => Task.FromResult<LabHostFacts?>(PassingFacts(request))));

    private static LabHostFacts PassingFacts(LabPreflightRequest request) =>
        new(request, Environment.MachineName, MeasurementTime,
            new HostCapabilities(true, false, 4500, 41L * 1024 * 1024 * 1024));

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => MeasurementTime;
    }

    private ResolvedProfile BuildResolved()
    {
        Profile profile = new()
        {
            SchemaVersion = "0.1.0",
            Id = "r-05-fixture",
            Revision = 1,
            Name = "R-05 fixture",
            OsFamily = "windows",
            Isolation = new ProfileIsolation { Mode = "offline", ScopeRequired = false },
            BaseImage = new ProfileBaseImage { Id = "img", Version = "1.0.0", Sha256 = new string('0', 64) },
            Resources = new ProfileResources { Vcpu = 2, MemoryMiB = 4096, DiskGiB = 40 },
            Integration = new ProfileIntegration { Clipboard = false, Usb = false, HostMounts = [], Passthrough = [], EnhancedSession = false },
            Confirmations = ["start", "destroy"],
            Tools = [new ProfileTool { Adapter = "noop", Version = "1.0.0", Side = "host" }],
            Steps = [new ProfileStep { Id = "s1", Type = "preflight" }],
            Evidence = new ProfileEvidence { RetentionDays = 30 },
        };
        return new ResolvedProfile(profile, Sha256: new string('a', 64), ExtendsChain: ["r-05-fixture"]);
    }

    private sealed class StubBackend : ILabHyperVBackend
    {
        public System.Collections.Generic.List<string> DisksCreated { get; } = [];
        public System.Collections.Generic.List<string> DiskDeleteCalls { get; } = [];
        public bool FailOnDiskCreate { get; init; }
        public bool FailOnVmCreate { get; init; }

        public Task<ApiResponse> VerifyOwnershipAsync(Lab lab, bool allowMissing, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse.Ok());

        public Task<ApiResponse> CreateDifferencingDiskAsync(string baseImagePath, string diffDiskPath, CancellationToken cancellationToken = default)
        {
            if (FailOnDiskCreate) return Task.FromResult(ApiResponse.Fail("stub: disk create refused"));
            DisksCreated.Add(diffDiskPath);
            return Task.FromResult(ApiResponse.Ok());
        }

        public Task<ApiResponse<LabResourceBinding>> CreateVmAsync(string vmName, string diffDiskPath, int vcpu, int memoryMiB, string? switchId, CancellationToken cancellationToken = default)
        {
            if (FailOnVmCreate) return Task.FromResult(ApiResponse<LabResourceBinding>.Fail("stub: vm create refused"));
            return Task.FromResult(ApiResponse<LabResourceBinding>.Ok(new(Guid.NewGuid(), "fixture-disk")));
        }

        public Task<ApiResponse> StartVmAsync(Guid vmId, CancellationToken cancellationToken = default) => Task.FromResult(ApiResponse.Ok());
        public Task<ApiResponse> StopVmAsync(Guid vmId, CancellationToken cancellationToken = default) => Task.FromResult(ApiResponse.Ok());
        public Task<ApiResponse> DestroyVmAsync(Guid vmId, CancellationToken cancellationToken = default) => Task.FromResult(ApiResponse.Ok());
        public Task<ApiResponse> DeleteDiskAsync(string diskPath, CancellationToken cancellationToken = default)
        {
            DiskDeleteCalls.Add(diskPath);
            return Task.FromResult(ApiResponse.Ok());
        }
        public Task<ApiResponse<Guid>> CreateCheckpointAsync(Guid vmId, string checkpointName, LabCheckpointKind kind, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse<Guid>.Ok(Guid.NewGuid()));
        public Task<ApiResponse<System.Collections.Generic.IReadOnlyList<BackendCheckpoint>>> ListCheckpointsAsync(Guid vmId, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse<System.Collections.Generic.IReadOnlyList<BackendCheckpoint>>.Ok(System.Array.Empty<BackendCheckpoint>()));
        public Task<ApiResponse> RestoreCheckpointAsync(Guid vmId, Guid checkpointId, CancellationToken cancellationToken = default) => Task.FromResult(ApiResponse.Ok());
        public Task<ApiResponse> DeleteCheckpointAsync(Guid vmId, Guid checkpointId, CancellationToken cancellationToken = default) => Task.FromResult(ApiResponse.Ok());
    }
}
