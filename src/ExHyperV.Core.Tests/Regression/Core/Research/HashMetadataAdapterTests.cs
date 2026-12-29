using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// T08 — Host-side HashMetadataAdapter. Hashes once (three algorithms in a
/// single pass), reads file metadata, parses PE header defensively, writes
/// one JSON artifact per run.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class HashMetadataAdapterTests
{
    private string workRoot = string.Empty;

    [TestInitialize]
    public void CreateIsolatedWorkRoot()
    {
        workRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-AdapterTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workRoot);
    }

    [TestCleanup]
    public void RemoveIsolatedWorkRoot()
    {
        try { Directory.Delete(workRoot, recursive: true); } catch { /* best-effort */ }
    }

    [TestMethod]
    public async Task Preflight_MissingTarget_FailsWithError()
    {
        var adapter = new HashMetadataAdapter();
        string missing = Path.Combine(workRoot, "does-not-exist.bin");

        var result = await adapter.PreflightAsync(new AdapterInput(missing, new Dictionary<string, string>()), CancellationToken.None);

        Assert.IsTrue(result.Success);
        Assert.IsFalse(result.Data!.Ready);
        Assert.IsTrue(result.Data.Findings.Any(f => f.Code == "target.notFound" && f.Severity == ValidationSeverity.Error));
    }

    [TestMethod]
    public async Task Preflight_OversizeTarget_FailsWithError()
    {
        // Tighten MaxAdapterInputBytes to 4 bytes so any real file over-runs it.
        var tiny = ResearchSettings.Default with
        {
            Limits = ResearchSettings.Default.Limits with { MaxAdapterInputBytes = 4 },
        };
        var adapter = new HashMetadataAdapter(tiny);
        string path = ResearchFixtures.WriteNonPe(Path.Combine(workRoot, "sample.txt"));

        var result = await adapter.PreflightAsync(new AdapterInput(path, new Dictionary<string, string>()), CancellationToken.None);

        Assert.IsTrue(result.Success);
        Assert.IsFalse(result.Data!.Ready);
        Assert.IsTrue(result.Data.Findings.Any(f => f.Code == "target.oversize" && f.Severity == ValidationSeverity.Error));
    }

    [TestMethod]
    public async Task Preflight_HappyPath_ReturnsReady()
    {
        var adapter = new HashMetadataAdapter();
        string path = ResearchFixtures.WriteNonPe(Path.Combine(workRoot, "sample.txt"));

        var result = await adapter.PreflightAsync(new AdapterInput(path, new Dictionary<string, string>()), CancellationToken.None);

        Assert.IsTrue(result.Success);
        Assert.IsTrue(result.Data!.Ready);
    }

    [TestMethod]
    public async Task Preflight_TargetIsDirectory_FailsWithError()
    {
        var adapter = new HashMetadataAdapter();

        var result = await adapter.PreflightAsync(new AdapterInput(workRoot, new Dictionary<string, string>()), CancellationToken.None);

        Assert.IsTrue(result.Success);
        Assert.IsFalse(result.Data!.Ready);
        Assert.IsTrue(result.Data.Findings.Any(f => f.Code == "target.isDirectory"));
    }

    [TestMethod]
    public async Task Run_KnownBytes_ComputesExpectedSha256()
    {
        // "owned fixture" test vector:
        //   printf 'hello world' | sha256sum -> b94d27b9934d3e08a52e52d7da7dabfac484efe37a5380ee9088f7ace2efcde9
        string path = Path.Combine(workRoot, "known.bin");
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes("hello world"));
        string runDir = Path.Combine(workRoot, "run-known");
        var adapter = new HashMetadataAdapter();

        var result = await adapter.RunAsync(new AdapterInput(path, new Dictionary<string, string>()), runDir, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(1, result.Data!.Artifacts.Count);

        string artifactPath = Path.Combine(runDir, result.Data.Artifacts[0].RelativePath);
        HashMetadataResult payload = JsonSerializer.Deserialize(
            File.ReadAllBytes(artifactPath), AdapterJsonContext.Default.HashMetadataResult)!;
        Assert.AreEqual("b94d27b9934d3e08a52e52d7da7dabfac484efe37a5380ee9088f7ace2efcde9", payload.Sha256);
        Assert.AreEqual("2aae6c35c94fcfb415dbe95f408b9ce91ee846ed", payload.Sha1);
        Assert.AreEqual("5eb63bbbe01eeed093cb22bb8f5acdc3", payload.Md5);
        Assert.AreEqual(11, payload.SizeBytes);
        Assert.AreEqual(payload.Sha256, payload.InputSha256);
        Assert.AreEqual(path, payload.InputPath);
    }

    [TestMethod]
    public async Task Run_OnNonPeFile_OmitsPeMetadata_AndStillSucceeds()
    {
        string path = ResearchFixtures.WriteNonPe(Path.Combine(workRoot, "note.txt"));
        string runDir = Path.Combine(workRoot, "run-txt");
        var adapter = new HashMetadataAdapter();

        var result = await adapter.RunAsync(new AdapterInput(path, new Dictionary<string, string>()), runDir, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        HashMetadataResult payload = ReadPayload(runDir, result.Data!);
        Assert.IsFalse(payload.IsPe);
        Assert.IsNull(payload.PeFormat);
        Assert.IsNull(payload.Machine);
        Assert.IsNull(payload.Subsystem);
        Assert.IsNull(payload.EntryPoint);
        Assert.IsNull(payload.TimeDateStamp);
        Assert.IsNull(payload.PeParseError);
    }

    [TestMethod]
    public async Task Run_OnPeFile_EmitsPeMetadata()
    {
        string path = ResearchFixtures.WriteTinyPe(Path.Combine(workRoot, "tiny-pe.exe"));
        string runDir = Path.Combine(workRoot, "run-pe");
        var adapter = new HashMetadataAdapter();

        var result = await adapter.RunAsync(new AdapterInput(path, new Dictionary<string, string>()), runDir, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        HashMetadataResult payload = ReadPayload(runDir, result.Data!);
        Assert.IsTrue(payload.IsPe);
        Assert.IsNotNull(payload.PeFormat);
        Assert.IsNotNull(payload.Machine);
        Assert.IsNotNull(payload.Subsystem);
        Assert.IsNull(payload.PeParseError, "A well-formed PE must not report a parse error.");
    }

    [TestMethod]
    public async Task Run_OnFakeMzHeader_StillHashesAndSetsPeParseError()
    {
        // 32 bytes of "MZ" followed by zeros — loader will see the MZ signature,
        // PE header lookup will fail. Adapter must hash, mark isPe=true, and
        // record peParseError without failing the run.
        string path = Path.Combine(workRoot, "fake-pe.bin");
        byte[] bytes = new byte[32];
        bytes[0] = (byte)'M';
        bytes[1] = (byte)'Z';
        File.WriteAllBytes(path, bytes);
        string runDir = Path.Combine(workRoot, "run-fake");
        var adapter = new HashMetadataAdapter();

        var result = await adapter.RunAsync(new AdapterInput(path, new Dictionary<string, string>()), runDir, CancellationToken.None);

        Assert.IsTrue(result.Success, "Malformed PE must not fail the adapter; the hash still succeeded.");
        HashMetadataResult payload = ReadPayload(runDir, result.Data!);
        Assert.IsTrue(payload.IsPe);
        Assert.IsNotNull(payload.PeParseError);
        Assert.IsNull(payload.PeFormat, "A parse failure must not populate PE fields.");
    }

    [TestMethod]
    public async Task Run_DefenseInDepth_RefusesOversizeEvenIfPreflightSkipped()
    {
        var tiny = ResearchSettings.Default with
        {
            Limits = ResearchSettings.Default.Limits with { MaxAdapterInputBytes = 4 },
        };
        var adapter = new HashMetadataAdapter(tiny);
        string path = ResearchFixtures.WriteNonPe(Path.Combine(workRoot, "oversize.txt"));

        var result = await adapter.RunAsync(new AdapterInput(path, new Dictionary<string, string>()), Path.Combine(workRoot, "run"), CancellationToken.None);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.InvalidState, result.ErrorKind);
        StringAssert.Contains(result.Error!, "adapter.hashMetadata.target.oversize");
    }

    [TestMethod]
    public async Task Run_MissingTarget_FailsWithNotFound()
    {
        var adapter = new HashMetadataAdapter();
        string missing = Path.Combine(workRoot, "ghost.bin");

        var result = await adapter.RunAsync(new AdapterInput(missing, new Dictionary<string, string>()), Path.Combine(workRoot, "run"), CancellationToken.None);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.NotFound, result.ErrorKind);
    }

    [TestMethod]
    public async Task Collect_IsPassThrough_ReturnsSameArtifacts()
    {
        var adapter = new HashMetadataAdapter();
        var original = new AdapterOutput(
            [new CollectedArtifact("foo.json", new string('a', 64), 10, DateTimeOffset.UtcNow, "application/json")],
            new Dictionary<string, string> { ["k"] = "v" });

        var result = await adapter.CollectAsync(original, workRoot, CancellationToken.None);

        Assert.IsTrue(result.Success);
        Assert.AreSame(original, result.Data);
    }

    [TestMethod]
    public async Task Sanitize_IsNoOp_ReturnsSameArtifacts()
    {
        var adapter = new HashMetadataAdapter();
        var original = new AdapterOutput([], new Dictionary<string, string>());

        var result = await adapter.SanitizeAsync(original, workRoot, CancellationToken.None);

        Assert.IsTrue(result.Success);
        Assert.AreSame(original, result.Data);
    }

    [TestMethod]
    public async Task Cleanup_IsNoOp_ReturnsSuccess()
    {
        var adapter = new HashMetadataAdapter();

        var result = await adapter.CleanupAsync(workRoot, CancellationToken.None);

        Assert.IsTrue(result.Success);
    }

    [TestMethod]
    public void Metadata_ReportsStableId_AndCapabilities()
    {
        var adapter = new HashMetadataAdapter();

        Assert.AreEqual("hash-metadata", adapter.Metadata.Id);
        Assert.AreEqual("host", adapter.Metadata.Side);
        Assert.IsNull(adapter.Metadata.License);
        Assert.IsNull(adapter.Metadata.Verification);
        CollectionAssert.Contains(adapter.Metadata.Capabilities.ToArray(), "sha256");
        CollectionAssert.Contains(adapter.Metadata.Capabilities.ToArray(), "pe-metadata");
    }

    private static HashMetadataResult ReadPayload(string runDir, AdapterOutput output)
    {
        string path = Path.Combine(runDir, output.Artifacts[0].RelativePath);
        byte[] bytes = File.ReadAllBytes(path);
        HashMetadataResult? payload = JsonSerializer.Deserialize(bytes, AdapterJsonContext.Default.HashMetadataResult);
        Assert.IsNotNull(payload);
        // Cross-check: the artifact's sha256 field must equal the on-disk bytes' sha256.
        string disk = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        Assert.AreEqual(output.Artifacts[0].Sha256, disk, "artifact sha256 must equal bytes on disk.");
        return payload;
    }
}
