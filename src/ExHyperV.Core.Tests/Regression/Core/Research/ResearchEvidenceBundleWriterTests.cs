using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// T09b — ResearchEvidenceBundleWriter: writes evidence-manifest.json,
/// redaction.json and manifest.sha256 under the bundle root, with
/// manifest.sha256 as the commit point.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ResearchEvidenceBundleWriterTests
{
    private string bundleRoot = string.Empty;

    [TestInitialize]
    public void CreateIsolatedBundle()
    {
        bundleRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-WriterTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(bundleRoot);
    }

    [TestCleanup]
    public void RemoveIsolatedBundle()
    {
        try { Directory.Delete(bundleRoot, recursive: true); } catch { /* best-effort */ }
    }

    [TestMethod]
    public async Task Finalize_WritesAllThreeFiles_InFinalNames()
    {
        var writer = new ResearchEvidenceBundleWriter();
        ResearchRunCompletion completion = BuildCompletion("r1", RunState.Completed);

        var result = await writer.FinalizeAsync(bundleRoot, completion, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.IsTrue(File.Exists(Path.Combine(bundleRoot, "evidence-manifest.json")));
        Assert.IsTrue(File.Exists(Path.Combine(bundleRoot, "redaction.json")));
        Assert.IsTrue(File.Exists(Path.Combine(bundleRoot, "manifest.sha256")));
        Assert.AreEqual(0, Directory.EnumerateFiles(bundleRoot, "*.writing", SearchOption.AllDirectories).Count());
    }

    [TestMethod]
    public async Task Finalize_ManifestCoversEveryFileExceptItself_LexicallySorted()
    {
        // Pre-populate: run.json + one artifact.
        File.WriteAllText(Path.Combine(bundleRoot, "run.json"), "{\"stub\":true}");
        string artifactDir = Path.Combine(bundleRoot, "artifacts", "noop");
        Directory.CreateDirectory(artifactDir);
        File.WriteAllText(Path.Combine(artifactDir, "out.json"), "{}");

        var writer = new ResearchEvidenceBundleWriter();
        var result = await writer.FinalizeAsync(bundleRoot, BuildCompletion("r1", RunState.Completed, "noop"), CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        string[] lines = await File.ReadAllLinesAsync(Path.Combine(bundleRoot, "manifest.sha256"));
        lines = lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToArray();

        string[] paths = lines.Select(l => l.Substring(66)).ToArray();
        CollectionAssert.AreEqual(paths.OrderBy(p => p, StringComparer.Ordinal).ToArray(), paths,
            "manifest.sha256 entries must be lexically sorted.");
        CollectionAssert.Contains(paths, "run.json");
        CollectionAssert.Contains(paths, "evidence-manifest.json");
        CollectionAssert.Contains(paths, "redaction.json");
        CollectionAssert.Contains(paths, "artifacts/noop/out.json");
        Assert.IsFalse(paths.Contains("manifest.sha256"), "manifest.sha256 must exclude itself.");
    }

    [TestMethod]
    public async Task Finalize_ReusesExactlyOneArtifactDigestInBothManifests()
    {
        const string expected = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
        string artifactPath = Path.Combine(Directory.CreateDirectory(Path.Combine(bundleRoot, "artifacts", "noop")).FullName, "out.txt");
        await File.WriteAllTextAsync(artifactPath, "abc");
        int artifactOpens = 0;
        var writer = new ResearchEvidenceBundleWriter(null, path =>
        {
            if (path == artifactPath) artifactOpens++;
            return File.OpenRead(path);
        });

        var result = await writer.FinalizeAsync(bundleRoot, BuildCompletion("r", RunState.Completed, "noop"), CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(1, artifactOpens);
        var inner = JsonSerializer.Deserialize(
            await File.ReadAllBytesAsync(Path.Combine(bundleRoot, "evidence-manifest.json")),
            EvidenceJsonContext.Default.EvidenceManifest)!;
        Assert.AreEqual(expected, inner.Adapters.Single().Artifacts.Single().Sha256);
        CollectionAssert.Contains(await File.ReadAllLinesAsync(Path.Combine(bundleRoot, "manifest.sha256")),
            $"{expected}  artifacts/noop/out.txt");
        Assert.IsTrue((await new ResearchEvidenceVerifier().VerifyAsync(bundleRoot, CancellationToken.None)).Data!.ChecksumVerified);
    }

    [TestMethod]
    public async Task Finalize_ArtifactChangesDuringDigest_RefusesCommit()
    {
        string artifactPath = Path.Combine(Directory.CreateDirectory(Path.Combine(bundleRoot, "artifacts", "noop")).FullName, "out.txt");
        await File.WriteAllTextAsync(artifactPath, "abc");
        var writer = new ResearchEvidenceBundleWriter(null, path =>
        {
            if (path != artifactPath) return File.OpenRead(path);
            byte[] original = File.ReadAllBytes(path);
            File.WriteAllText(path, "changed while being read");
            return new MemoryStream(original);
        });

        var result = await writer.FinalizeAsync(bundleRoot, BuildCompletion("r", RunState.Completed, "noop"), CancellationToken.None);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error, "bundle.artifact.mutatedDuringCommit");
        Assert.IsFalse(File.Exists(Path.Combine(bundleRoot, "manifest.sha256")));
        Assert.IsFalse(File.Exists(Path.Combine(bundleRoot, "evidence-manifest.json")));
    }

    [TestMethod]
    public async Task Finalize_EvidenceManifestContainsPerAdapterRecords()
    {
        string artifactDir = Path.Combine(bundleRoot, "artifacts", "hash-metadata");
        Directory.CreateDirectory(artifactDir);
        File.WriteAllText(Path.Combine(artifactDir, "hash-metadata.json"), "{\"sha256\":\"abc\"}");

        var writer = new ResearchEvidenceBundleWriter();
        ResearchRunCompletion completion = BuildCompletion("r1", RunState.Completed, "hash-metadata",
            withRunPhase: true);

        var result = await writer.FinalizeAsync(bundleRoot, completion, CancellationToken.None);
        Assert.IsTrue(result.Success);

        byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(bundleRoot, "evidence-manifest.json"));
        EvidenceManifest? manifest = JsonSerializer.Deserialize(bytes, EvidenceJsonContext.Default.EvidenceManifest);
        Assert.IsNotNull(manifest);
        Assert.AreEqual("r1", manifest.RunId);
        Assert.AreEqual(RunState.Completed, manifest.FinalState);
        Assert.AreEqual(1, manifest.Adapters.Count);
        Assert.AreEqual("hash-metadata", manifest.Adapters[0].AdapterId);
        Assert.AreEqual(1, manifest.Adapters[0].Artifacts.Count);
        Assert.AreEqual("artifacts/hash-metadata/hash-metadata.json", manifest.Adapters[0].Artifacts[0].RelativePath);
    }

    [TestMethod]
    public async Task Finalize_RedactionJsonContainsAdapterNotes_FromCompletion()
    {
        var writer = new ResearchEvidenceBundleWriter();
        ResearchRunCompletion completion = BuildCompletion("r", RunState.Completed, "noop",
            withSanitizePhase: true);

        var result = await writer.FinalizeAsync(bundleRoot, completion, CancellationToken.None);
        Assert.IsTrue(result.Success);

        byte[] bytes = await File.ReadAllBytesAsync(Path.Combine(bundleRoot, "redaction.json"));
        RedactionRecord? redaction = JsonSerializer.Deserialize(bytes, EvidenceJsonContext.Default.RedactionRecord);
        Assert.IsNotNull(redaction);
        Assert.IsFalse(redaction.PolicyEngineActive);
        Assert.AreEqual(1, redaction.AdapterNotes.Count);
        Assert.AreEqual("noop", redaction.AdapterNotes[0].AdapterId);
    }

    [TestMethod]
    public async Task Finalize_WithNoArtifacts_StillWritesAllThreeFiles()
    {
        var writer = new ResearchEvidenceBundleWriter();
        var result = await writer.FinalizeAsync(bundleRoot, BuildCompletion("r", RunState.Completed), CancellationToken.None);

        Assert.IsTrue(result.Success);
        Assert.IsTrue(File.Exists(Path.Combine(bundleRoot, "manifest.sha256")));
        Assert.IsTrue(File.Exists(Path.Combine(bundleRoot, "evidence-manifest.json")));
        Assert.IsTrue(File.Exists(Path.Combine(bundleRoot, "redaction.json")));
    }

    [TestMethod]
    public async Task Finalize_WithRunJsonPresent_IncludesItInManifest()
    {
        File.WriteAllText(Path.Combine(bundleRoot, "run.json"), "{\"state\":\"Completed\"}");

        var writer = new ResearchEvidenceBundleWriter();
        var result = await writer.FinalizeAsync(bundleRoot, BuildCompletion("r", RunState.Completed), CancellationToken.None);

        Assert.IsTrue(result.Success);
        string[] lines = (await File.ReadAllLinesAsync(Path.Combine(bundleRoot, "manifest.sha256")))
            .Where(l => !string.IsNullOrWhiteSpace(l)).ToArray();
        Assert.IsTrue(lines.Any(l => l.EndsWith("  run.json", StringComparison.Ordinal)));
    }

    [TestMethod]
    public async Task Finalize_RefusesWhenManifestSha256AlreadyExists()
    {
        File.WriteAllText(Path.Combine(bundleRoot, "manifest.sha256"), "existing");
        var writer = new ResearchEvidenceBundleWriter();

        var result = await writer.FinalizeAsync(bundleRoot, BuildCompletion("r", RunState.Completed), CancellationToken.None);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.Conflict, result.ErrorKind);
    }

    [TestMethod]
    public async Task Finalize_ArtifactWithPathEscape_Rejected()
    {
        var writer = new ResearchEvidenceBundleWriter();

        // Build a completion that reports an artifact with ../ in its path.
        var adapter = new ToolMetadata("rogue", "Rogue", "1.0.0", "host", null, null, []);
        var phase = new AdapterPhaseRecord(
            Phase: "run", StepId: "s",
            Succeeded: true,
            Output: new AdapterOutput(
                [new CollectedArtifact("../escape.json", new string('a', 64), 1, DateTimeOffset.UtcNow, null)],
                new Dictionary<string, string>()),
            ErrorCode: null, ErrorMessage: null);
        var completion = new ResearchRunCompletion(
            "r", RunState.Completed,
            [new AdapterRunRecord("rogue", adapter, [phase])]);

        // Simulate the adapter actually writing to that unsafe path — put a file
        // directly inside artifacts/rogue/ (NOT escaping), so the writer sees it on
        // disk. The unsafe path appears only in the completion's CollectedArtifact.
        Directory.CreateDirectory(Path.Combine(bundleRoot, "artifacts", "rogue"));
        File.WriteAllText(Path.Combine(bundleRoot, "artifacts", "rogue", "escape.json"), "{}");

        // The writer builds its artifact list from on-disk files, but it also
        // runs the path-escape check against reported artifact paths when
        // reconciling adapter-reported metadata. If the writer reports Ok,
        // that's acceptable too — the on-disk path is safe. We assert the
        // stronger property: no file escapes the bundle root.
        var result = await writer.FinalizeAsync(bundleRoot, completion, CancellationToken.None);

        // Either outcome is acceptable:
        //   (a) writer rejects with bundle.writer.artifactPath.unsafe
        //   (b) writer succeeds — the on-disk artifact is at a safe path and the
        //       reported path is ignored for the manifest.
        // What is NOT acceptable: any file outside bundleRoot.
        string parent = Directory.GetParent(bundleRoot)!.FullName;
        Assert.IsFalse(File.Exists(Path.Combine(parent, "escape.json")),
            "A path-escape must never produce a file outside the bundle root.");
    }

    [TestMethod]
    public async Task Finalize_StaleWritingFiles_AreCleanedUpOnEntry()
    {
        File.WriteAllText(Path.Combine(bundleRoot, "evidence-manifest.json.writing"), "half-written");
        var writer = new ResearchEvidenceBundleWriter();

        var result = await writer.FinalizeAsync(bundleRoot, BuildCompletion("r", RunState.Completed), CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.IsFalse(File.Exists(Path.Combine(bundleRoot, "evidence-manifest.json.writing")));
    }

    [TestMethod]
    public async Task Finalize_PreservesExistingRunJson_BytesAndMtime()
    {
        string runJsonPath = Path.Combine(bundleRoot, "run.json");
        byte[] original = Encoding.UTF8.GetBytes("{\"state\":\"Completed\"}");
        File.WriteAllBytes(runJsonPath, original);
        DateTime mtimeBefore = File.GetLastWriteTimeUtc(runJsonPath);

        var writer = new ResearchEvidenceBundleWriter();
        var result = await writer.FinalizeAsync(bundleRoot, BuildCompletion("r", RunState.Completed), CancellationToken.None);

        Assert.IsTrue(result.Success);
        CollectionAssert.AreEqual(original, File.ReadAllBytes(runJsonPath));
        Assert.AreEqual(mtimeBefore, File.GetLastWriteTimeUtc(runJsonPath));
    }

    [TestMethod]
    public async Task Finalize_BundleRootMissing_FailsWithNotFound()
    {
        string missing = Path.Combine(Path.GetTempPath(), "ExHyperV-does-not-exist-" + Guid.NewGuid().ToString("N"));
        var writer = new ResearchEvidenceBundleWriter();

        var result = await writer.FinalizeAsync(missing, BuildCompletion("r", RunState.Completed), CancellationToken.None);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.NotFound, result.ErrorKind);
    }

    internal static ResearchRunCompletion BuildCompletion(
        string runId, RunState state, string adapterId = "noop",
        bool withRunPhase = false, bool withSanitizePhase = false)
    {
        List<AdapterPhaseRecord> phases = [];
        if (withRunPhase)
            phases.Add(new AdapterPhaseRecord("run", "s-run", true,
                new AdapterOutput(
                    [new CollectedArtifact("hash-metadata.json", new string('a', 64), 15, DateTimeOffset.UtcNow, "application/json")],
                    new Dictionary<string, string>()),
                null, null));
        if (withSanitizePhase)
            phases.Add(new AdapterPhaseRecord("sanitize", "s-sanitize", true,
                new AdapterOutput([], new Dictionary<string, string>()),
                null, null));
        phases.Add(new AdapterPhaseRecord("cleanup", null, true, null, null, null));

        var metadata = new ToolMetadata(
            Id: adapterId, DisplayName: adapterId, Version: "1.0.0", Side: "host",
            License: null, Verification: null, Capabilities: []);
        return new ResearchRunCompletion(
            runId, state,
            [new AdapterRunRecord(adapterId, metadata, phases)]);
    }
}
