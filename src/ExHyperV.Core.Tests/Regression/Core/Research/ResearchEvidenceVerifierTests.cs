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
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// T09b — ResearchEvidenceVerifier: verifies a committed bundle against
/// manifest.sha256. Hard-fails on tamper or incompleteness; warns on
/// legitimate post-write annotations.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ResearchEvidenceVerifierTests
{
    private string bundleRoot = string.Empty;

    [TestInitialize]
    public void CreateBundle()
    {
        bundleRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-VerifierTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(bundleRoot);
    }

    [TestCleanup]
    public void RemoveBundle()
    {
        try { Directory.Delete(bundleRoot, recursive: true); } catch { /* best-effort */ }
    }

    [TestMethod]
    public async Task Verify_FreshlyWrittenBundle_Succeeds()
    {
        await WriteBundleWithOneArtifact();
        var verifier = new ResearchEvidenceVerifier();

        var result = await verifier.VerifyAsync(bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.IsTrue(result.Data!.Verified, "A freshly-written bundle must verify.");
        Assert.IsFalse(result.Data.Problems.Any());
    }

    [TestMethod]
    public async Task Verify_ModifiedArtifact_FailsWithContentModified()
    {
        await WriteBundleWithOneArtifact();
        string artifact = Path.Combine(bundleRoot, "artifacts", "noop", "out.json");
        File.WriteAllText(artifact, "{\"tampered\":true}");
        var verifier = new ResearchEvidenceVerifier();

        var result = await verifier.VerifyAsync(bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success);
        Assert.IsFalse(result.Data!.Verified);
        Assert.IsTrue(result.Data.Problems.Any(p => p.Code == "bundle.contentModified" && p.Severity == ValidationSeverity.Error));
    }

    [TestMethod]
    public async Task Verify_RemovedListedFile_FailsWithFileRemoved()
    {
        await WriteBundleWithOneArtifact();
        File.Delete(Path.Combine(bundleRoot, "artifacts", "noop", "out.json"));
        var verifier = new ResearchEvidenceVerifier();

        var result = await verifier.VerifyAsync(bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success);
        Assert.IsFalse(result.Data!.Verified);
        Assert.IsTrue(result.Data.Problems.Any(p => p.Code == "bundle.fileRemoved" && p.Severity == ValidationSeverity.Error));
    }

    [TestMethod]
    public async Task Verify_UnlistedFile_WarnsButSucceeds()
    {
        await WriteBundleWithOneArtifact();
        File.WriteAllText(Path.Combine(bundleRoot, "notes.md"), "post-write annotation");
        var verifier = new ResearchEvidenceVerifier();

        var result = await verifier.VerifyAsync(bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success);
        Assert.IsTrue(result.Data!.Verified, "An unlisted post-write file must not fail verification.");
        Assert.IsTrue(result.Data.Problems.Any(p => p.Code == "bundle.extraFile" && p.Severity == ValidationSeverity.Warning));
    }

    [TestMethod]
    public async Task Verify_MissingManifestSha256_FailsWithIncomplete()
    {
        await WriteBundleWithOneArtifact();
        File.Delete(Path.Combine(bundleRoot, "manifest.sha256"));
        var verifier = new ResearchEvidenceVerifier();

        var result = await verifier.VerifyAsync(bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success);
        Assert.IsFalse(result.Data!.Verified);
        Assert.IsTrue(result.Data.Problems.Any(p => p.Code == "bundle.missingManifest" && p.Severity == ValidationSeverity.Error));
    }

    [TestMethod]
    public async Task Verify_WritingSuffixFilePresent_FailsWithIncomplete()
    {
        await WriteBundleWithOneArtifact();
        File.WriteAllText(Path.Combine(bundleRoot, "evidence-manifest.json.writing"), "half-written");
        var verifier = new ResearchEvidenceVerifier();

        var result = await verifier.VerifyAsync(bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success);
        Assert.IsFalse(result.Data!.Verified);
        Assert.IsTrue(result.Data.Problems.Any(p => p.Code == "bundle.incomplete" && p.Severity == ValidationSeverity.Error));
    }

    [TestMethod]
    public async Task Verify_CorruptManifest_FailsWithManifestCorrupt()
    {
        await WriteBundleWithOneArtifact();
        File.WriteAllText(Path.Combine(bundleRoot, "manifest.sha256"), "not a sha256sum line");
        var verifier = new ResearchEvidenceVerifier();

        var result = await verifier.VerifyAsync(bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success);
        Assert.IsFalse(result.Data!.Verified);
        Assert.IsTrue(result.Data.Problems.Any(p => p.Code == "bundle.manifestCorrupt"));
    }

    [TestMethod]
    public async Task Verify_TamperedRunJson_FailsWithContentModified()
    {
        // run.json is covered by the manifest, so editing it after commit = tamper.
        await WriteBundleWithRunJsonAndArtifact();
        File.WriteAllText(Path.Combine(bundleRoot, "run.json"), "{\"tampered\":true}");
        var verifier = new ResearchEvidenceVerifier();

        var result = await verifier.VerifyAsync(bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success);
        Assert.IsFalse(result.Data!.Verified);
        Assert.IsTrue(result.Data.Problems.Any(p => p.Code == "bundle.contentModified"
            && p.Message.Contains("run.json", StringComparison.Ordinal)));
    }

    // SHA-256 of the UTF-8 bytes for "abc".
    private const string FixtureHash = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";

    [TestMethod]
    [DataRow("../sibling.txt")]
    [DataRow(@"nested\../entry.txt")]
    [DataRow("../{bundle}-sibling/entry.txt")]
    [DataRow("/entry.txt")]
    [DataRow(@"\entry.txt")]
    [DataRow(@"C:entry.txt")]
    [DataRow(@"C:\entry.txt")]
    [DataRow(@"\\fixture.invalid\share\entry.txt")]
    [DataRow(@"\\?\C:\entry.txt")]
    [DataRow(@"\\.\C:\entry.txt")]
    [DataRow("entry.txt:stream")]
    [DataRow("nested//entry.txt")]
    [DataRow("nested/./entry.txt")]
    [DataRow("nested/entry.txt/")]
    [DataRow("nested/entry.txt.")]
    [DataRow("nested/entry.txt ")]
    [DataRow("nested/entry?.txt")]
    [DataRow("nested/NUL.txt")]
    [DataRow("nested/COM\u00b9.txt")]
    public async Task Verify_UnsafeEntryRefusesWholeManifestBeforeAccess(string invalidEntry)
    {
        string entry = invalidEntry.Replace("{bundle}", Path.GetFileName(bundleRoot), StringComparison.Ordinal);
        await File.WriteAllLinesAsync(Path.Combine(bundleRoot, "manifest.sha256"),
            [$"{FixtureHash}  valid.txt", $"{FixtureHash}  {entry}"]);
        List<(string Operation, string Path)> accesses = [];
        var verifier = RecordingVerifier(accesses);

        var result = await verifier.VerifyAsync(bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.IsFalse(result.Data!.Verified);
        Assert.AreEqual("bundle.manifest.entryEscape", result.Data.Problems.Single().Code);
        Assert.AreEqual(0, result.Data.Files.Count);
        Assert.AreEqual(0, accesses.Count);
    }

    [TestMethod]
    [DataRow("nested/entry.txt")]
    [DataRow(@"nested\entry.txt")]
    public async Task Verify_NestedEntryUsesSameCanonicalPathForProbeAndOpen(string entry)
    {
        string nested = Path.Combine(bundleRoot, "nested");
        Directory.CreateDirectory(nested);
        string path = Path.Combine(nested, "entry.txt");
        await File.WriteAllTextAsync(path, "abc");
        await File.WriteAllTextAsync(Path.Combine(bundleRoot, "manifest.sha256"), $"{FixtureHash}  {entry}");
        List<(string Operation, string Path)> accesses = [];

        var result = await RecordingVerifier(accesses).VerifyAsync(bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.IsTrue(result.Data!.ChecksumVerified);
        Assert.AreEqual(entry, result.Data.Files.Single().RelativePath);
        Assert.IsEmpty(result.Data.ExtraFiles);
        CollectionAssert.AreEqual(new[] { ("exists", path), ("open", path) }, accesses);
    }

    [TestMethod]
    public async Task Verify_CancelledCallDoesNotAccessEntries()
    {
        await File.WriteAllTextAsync(Path.Combine(bundleRoot, "manifest.sha256"), $"{FixtureHash}  valid.txt");
        List<(string Operation, string Path)> accesses = [];

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => RecordingVerifier(accesses).VerifyAsync(bundleRoot, new CancellationToken(canceled: true)));

        Assert.IsEmpty(accesses);
    }

    [TestMethod]
    public async Task Verify_MalformedLaterChecksumDoesNotAccessEarlierEntry()
    {
        await File.WriteAllLinesAsync(Path.Combine(bundleRoot, "manifest.sha256"),
            [$"{FixtureHash}  valid.txt", $"{FixtureHash.ToUpperInvariant()}  other.txt"]);
        List<(string Operation, string Path)> accesses = [];

        var result = await RecordingVerifier(accesses).VerifyAsync(bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.IsFalse(result.Data!.ChecksumVerified);
        Assert.AreEqual("bundle.manifestCorrupt", result.Data.Problems.Single().Code);
        Assert.IsEmpty(result.Data.Files);
        Assert.IsEmpty(accesses);
    }

    [TestMethod]
    public async Task Verify_CorruptManifestStillReportsAnIncompleteWrite()
    {
        string sidecar = OperatingSystem.IsWindows() ? "fixture.WRITING" : "fixture.writing";
        await File.WriteAllTextAsync(Path.Combine(bundleRoot, sidecar), "interrupted");
        await File.WriteAllTextAsync(Path.Combine(bundleRoot, "manifest.sha256"), "malformed");

        var result = await new ResearchEvidenceVerifier().VerifyAsync(bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.IsFalse(result.Data!.ChecksumVerified);
        Assert.AreEqual(sidecar, result.Data.IncompleteFiles.Single());
        Assert.IsEmpty(result.Data.ExtraFiles);
        CollectionAssert.AreEquivalent(new[] { "bundle.incomplete", "bundle.manifestCorrupt" },
            result.Data.Problems.Select(p => p.Code).ToArray());
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Verify_MatchingFileChecksCannotHideDivergentArtifactInventory(bool missingOuterRow)
    {
        await WriteBundleWithOneArtifact();
        const string innerName = "evidence-manifest.json";
        string innerPath = Path.Combine(bundleRoot, innerName);
        EvidenceManifest inner = JsonSerializer.Deserialize(
            await File.ReadAllBytesAsync(innerPath), EvidenceJsonContext.Default.EvidenceManifest)!;
        var adapter = inner.Adapters.Single();
        var artifact = adapter.Artifacts.Single();
        var divergent = missingOuterRow
            ? artifact with { RelativePath = "artifacts/noop/unlisted.json" }
            : artifact with { Sha256 = new string('0', 64) };
        byte[] innerBytes = JsonSerializer.SerializeToUtf8Bytes(
            inner with { Adapters = [adapter with { Artifacts = [divergent] }] }, EvidenceJsonContext.Default.EvidenceManifest);
        await File.WriteAllBytesAsync(innerPath, innerBytes);
        string manifestPath = Path.Combine(bundleRoot, "manifest.sha256");
        string newInnerHash = Convert.ToHexStringLower(SHA256.HashData(innerBytes));
        string[] rows = await File.ReadAllLinesAsync(manifestPath);
        await File.WriteAllLinesAsync(manifestPath, rows.Select(row => row.EndsWith($"  {innerName}", StringComparison.Ordinal)
            ? $"{newInnerHash}  {innerName}"
            : row));

        var result = await new ResearchEvidenceVerifier().VerifyAsync(bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.IsFalse(result.Data!.ChecksumVerified);
        Assert.IsTrue(result.Data.Files.All(check => check.Status == BundleFileStatus.Match));
        Assert.IsTrue(result.Data.Problems.Any(p => p.Code == "bundle.manifest.artifactMismatch"));
    }

    [TestMethod]
    public async Task Verify_EvidenceManifestPresentWithoutChecksumRowFails()
    {
        await WriteBundleWithOneArtifact();
        string manifest = Path.Combine(bundleRoot, "manifest.sha256");
        string[] rows = await File.ReadAllLinesAsync(manifest);
        await File.WriteAllLinesAsync(manifest,
            rows.Where(row => !row.EndsWith("  evidence-manifest.json", StringComparison.Ordinal)));

        var result = await new ResearchEvidenceVerifier().VerifyAsync(bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.IsFalse(result.Data!.ChecksumVerified);
        Assert.IsTrue(result.Data.Problems.Any(p => p.Code == "bundle.manifest.innerUnlisted"));
    }

    private static ResearchEvidenceVerifier RecordingVerifier(List<(string Operation, string Path)> accesses)
        => new(
            path =>
            {
                accesses.Add(("exists", path));
                return true;
            },
            path =>
            {
                accesses.Add(("open", path));
                return new MemoryStream(Encoding.UTF8.GetBytes("abc"));
            });

    private async Task WriteBundleWithOneArtifact()
    {
        Directory.CreateDirectory(Path.Combine(bundleRoot, "artifacts", "noop"));
        File.WriteAllText(Path.Combine(bundleRoot, "artifacts", "noop", "out.json"), "{\"v\":1}");

        var writer = new ResearchEvidenceBundleWriter();
        var result = await writer.FinalizeAsync(
            bundleRoot,
            ResearchEvidenceBundleWriterTests.BuildCompletion("r", RunState.Completed, "noop"),
            CancellationToken.None);
        Assert.IsTrue(result.Success, result.Error);
    }

    private async Task WriteBundleWithRunJsonAndArtifact()
    {
        File.WriteAllText(Path.Combine(bundleRoot, "run.json"), "{\"state\":\"Completed\"}");
        Directory.CreateDirectory(Path.Combine(bundleRoot, "artifacts", "noop"));
        File.WriteAllText(Path.Combine(bundleRoot, "artifacts", "noop", "out.json"), "{}");

        var writer = new ResearchEvidenceBundleWriter();
        var result = await writer.FinalizeAsync(
            bundleRoot,
            ResearchEvidenceBundleWriterTests.BuildCompletion("r", RunState.Completed, "noop"),
            CancellationToken.None);
        Assert.IsTrue(result.Success, result.Error);
    }
}
