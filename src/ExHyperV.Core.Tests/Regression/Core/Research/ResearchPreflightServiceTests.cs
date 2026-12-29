using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// Preflight is fail-closed. Every "could not measure" path must be an Error.
/// Insufficient resources are Errors; tight resources are Warnings; sufficient
/// are Preference-tier (visible but informational).
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ResearchPreflightServiceTests
{
    private string workspace = string.Empty;

    [TestInitialize]
    public void CreateWorkspace()
    {
        workspace = Path.Combine(Path.GetTempPath(), "ExHyperV-PreflightTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspace);
    }

    [TestCleanup]
    public void RemoveWorkspace()
    {
        try { Directory.Delete(workspace, recursive: true); } catch { /* best-effort */ }
    }

    [TestMethod]
    public async Task HyperVUnavailable_ReturnsErrorFinding()
    {
        ResearchPreflightService service = new();
        PreflightContext ctx = new(
            BaseImagePath: CreateFakeVhdx(),
            Host: HappyHost() with { HyperVAvailable = false });

        PreflightResult result = (await service.RunAsync(BuildResolved(), ctx)).Data!;

        PreflightCheck? hv = result.Checks.FirstOrDefault(c => c.Id == "probe.hyperv.unavailable");
        Assert.IsNotNull(hv, "Expected an Error finding when Hyper-V is unavailable.");
        Assert.AreEqual(ValidationSeverity.Error, hv.Severity);
        Assert.IsTrue(result.HasBlockingErrors);
    }

    [TestMethod]
    public async Task BaseImagePathMissing_ReturnsError()
    {
        ResearchPreflightService service = new();
        PreflightContext ctx = new(
            BaseImagePath: Path.Combine(workspace, "does-not-exist.vhdx"),
            Host: HappyHost());

        PreflightResult result = (await service.RunAsync(BuildResolved(), ctx)).Data!;

        PreflightCheck? missing = result.Checks.FirstOrDefault(c => c.Id == "probe.baseImage.path.missing");
        Assert.IsNotNull(missing);
        Assert.AreEqual(ValidationSeverity.Error, missing.Severity);
    }

    [TestMethod]
    public async Task BaseImagePathEmpty_ReturnsError()
    {
        ResearchPreflightService service = new();
        PreflightContext ctx = new(BaseImagePath: "   ", Host: HappyHost());

        PreflightResult result = (await service.RunAsync(BuildResolved(), ctx)).Data!;

        PreflightCheck? absent = result.Checks.FirstOrDefault(c => c.Id == "probe.baseImage.path.absent");
        Assert.IsNotNull(absent);
        Assert.AreEqual(ValidationSeverity.Error, absent.Severity);
    }

    [TestMethod]
    public async Task BaseImageReadable_ReturnsPreference_WithMeasuredSize()
    {
        ResearchPreflightService service = new();
        PreflightContext ctx = new(BaseImagePath: CreateFakeVhdx(bytes: 4096), Host: HappyHost());

        PreflightResult result = (await service.RunAsync(BuildResolved(), ctx)).Data!;

        PreflightCheck? readable = result.Checks.FirstOrDefault(c => c.Id == "probe.baseImage.readable");
        Assert.IsNotNull(readable);
        Assert.AreEqual(ValidationSeverity.Preference, readable.Severity);
        StringAssert.Contains(readable.Measured!, "4096 bytes");
    }

    [TestMethod]
    public async Task MemoryInconclusive_FailsClosed_WithErrorFinding()
    {
        ResearchPreflightService service = new();
        PreflightContext ctx = new(BaseImagePath: CreateFakeVhdx(), Host: HappyHost() with { FreeMemoryMiB = -1 });

        PreflightResult result = (await service.RunAsync(BuildResolved(), ctx)).Data!;

        PreflightCheck? inc = result.Checks.FirstOrDefault(c => c.Id == "probe.resources.memory.inconclusive");
        Assert.IsNotNull(inc, "Fail-closed: a probe that cannot measure is an Error, not a skip.");
        Assert.AreEqual(ValidationSeverity.Error, inc.Severity);
    }

    [TestMethod]
    public async Task MemoryInsufficient_ReturnsError()
    {
        ResearchPreflightService service = new();
        // Profile asks 4096 MiB; host has 2048.
        PreflightContext ctx = new(BaseImagePath: CreateFakeVhdx(), Host: HappyHost() with { FreeMemoryMiB = 2048 });

        PreflightResult result = (await service.RunAsync(BuildResolved(), ctx)).Data!;

        PreflightCheck? ins = result.Checks.FirstOrDefault(c => c.Id == "probe.resources.memory.insufficient");
        Assert.IsNotNull(ins);
        Assert.AreEqual(ValidationSeverity.Error, ins.Severity);
        StringAssert.Contains(ins.Measured!, "2048 / 4096 MiB");
    }

    [TestMethod]
    public async Task MemoryTight_ReturnsWarning()
    {
        ResearchPreflightService service = new();
        // Profile asks 4096; host has 4512 — 416 MiB margin, under 1024 MiB tight threshold.
        PreflightContext ctx = new(BaseImagePath: CreateFakeVhdx(), Host: HappyHost() with { FreeMemoryMiB = 4512 });

        PreflightResult result = (await service.RunAsync(BuildResolved(), ctx)).Data!;

        PreflightCheck? tight = result.Checks.FirstOrDefault(c => c.Id == "probe.resources.memory.tight");
        Assert.IsNotNull(tight);
        Assert.AreEqual(ValidationSeverity.Warning, tight.Severity);
        Assert.IsFalse(result.HasBlockingErrors, "A tight margin warns but does not block.");
    }

    [TestMethod]
    public async Task MemoryOk_ReturnsPreference()
    {
        ResearchPreflightService service = new();
        // Profile asks 4096; host has 16384 — comfortable margin.
        PreflightContext ctx = new(BaseImagePath: CreateFakeVhdx(), Host: HappyHost() with { FreeMemoryMiB = 16384 });

        PreflightResult result = (await service.RunAsync(BuildResolved(), ctx)).Data!;

        PreflightCheck? ok = result.Checks.FirstOrDefault(c => c.Id == "probe.resources.memory.ok");
        Assert.IsNotNull(ok);
        Assert.AreEqual(ValidationSeverity.Preference, ok.Severity);
    }

    [TestMethod]
    public async Task DiskInconclusive_FailsClosed_WithErrorFinding()
    {
        ResearchPreflightService service = new();
        PreflightContext ctx = new(BaseImagePath: CreateFakeVhdx(), Host: HappyHost() with { FreeDiskBytes = -1 });

        PreflightResult result = (await service.RunAsync(BuildResolved(), ctx)).Data!;

        PreflightCheck? inc = result.Checks.FirstOrDefault(c => c.Id == "probe.resources.disk.inconclusive");
        Assert.IsNotNull(inc);
        Assert.AreEqual(ValidationSeverity.Error, inc.Severity);
    }

    [TestMethod]
    public async Task DiskInsufficient_ReturnsError()
    {
        ResearchPreflightService service = new();
        // Profile asks 40 GiB; host has 10 GiB.
        PreflightContext ctx = new(BaseImagePath: CreateFakeVhdx(), Host: HappyHost() with { FreeDiskBytes = 10L * 1024 * 1024 * 1024 });

        PreflightResult result = (await service.RunAsync(BuildResolved(), ctx)).Data!;

        PreflightCheck? ins = result.Checks.FirstOrDefault(c => c.Id == "probe.resources.disk.insufficient");
        Assert.IsNotNull(ins);
        Assert.AreEqual(ValidationSeverity.Error, ins.Severity);
    }

    [TestMethod]
    public async Task CheckpointsUnavailable_IsPreferenceOnly_UntilTicket14()
    {
        ResearchPreflightService service = new();
        PreflightContext ctx = new(BaseImagePath: CreateFakeVhdx(), Host: HappyHost() with { CheckpointsAvailable = false });

        PreflightResult result = (await service.RunAsync(BuildResolved(), ctx)).Data!;

        PreflightCheck? cp = result.Checks.FirstOrDefault(c => c.Id == "probe.checkpoints.unavailable");
        Assert.IsNotNull(cp);
        Assert.AreEqual(ValidationSeverity.Preference, cp.Severity);
        Assert.IsFalse(result.HasBlockingErrors,
            "Checkpoints absence is informational until ticket 14 adds a profile-level requirement.");
    }

    [TestMethod]
    public async Task HappyPath_ProducesNoBlockingErrors()
    {
        ResearchPreflightService service = new();
        PreflightContext ctx = new(BaseImagePath: CreateFakeVhdx(), Host: HappyHost());

        PreflightResult result = (await service.RunAsync(BuildResolved(), ctx)).Data!;

        Assert.IsFalse(result.HasBlockingErrors, "Happy-path preflight must not produce any Error.");
        Assert.AreEqual(5, result.Checks.Count, "Expected five probes in T04's MVP set.");
    }

    [TestMethod]
    public void HasBlockingErrors_TrueWhenAnyErrorPresent()
    {
        PreflightResult result = new([
            new PreflightCheck("a", ValidationSeverity.Preference, "ok"),
            new PreflightCheck("b", ValidationSeverity.Error, "boom"),
            new PreflightCheck("c", ValidationSeverity.Warning, "tight"),
        ]);

        Assert.IsTrue(result.HasBlockingErrors);
    }

    private static HostCapabilities HappyHost() => new(
        HyperVAvailable: true,
        CheckpointsAvailable: true,
        FreeMemoryMiB: 16384,
        FreeDiskBytes: 200L * 1024 * 1024 * 1024);

    private string CreateFakeVhdx(int bytes = 1024)
    {
        string path = Path.Combine(workspace, $"fake-{Guid.NewGuid():N}.vhdx");
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    private static ResolvedProfile BuildResolved()
    {
        Profile profile = new()
        {
            SchemaVersion = "0.1.0",
            Id = "preflight-fixture",
            Revision = 1,
            Name = "Preflight Fixture",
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
        return new ResolvedProfile(profile, Sha256: new string('a', 64), ExtendsChain: ["preflight-fixture"]);
    }
}
