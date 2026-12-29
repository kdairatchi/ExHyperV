using System;
using System.IO;
using System.Linq;
using System.Text;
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
