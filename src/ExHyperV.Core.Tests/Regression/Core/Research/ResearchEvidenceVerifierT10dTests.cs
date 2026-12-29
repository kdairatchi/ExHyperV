using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Research;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core.Research;

/// <summary>
/// T10d verifier contract: the result distinguishes missing / modified
/// (in <c>Files</c>) from extra (in <c>ExtraFiles</c>) and incomplete
/// (in <c>IncompleteFiles</c>); integrity is reported as
/// <c>ChecksumVerified</c>; authenticated provenance is reported as
/// <c>ProvenanceVerified</c> and is null in v0.1 (see ADR 0001).
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ResearchEvidenceVerifierT10dTests
{
    private string bundleRoot = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        bundleRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-VerifierT10d", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(bundleRoot);
    }

    [TestCleanup]
    public void Teardown()
    {
        try { Directory.Delete(bundleRoot, recursive: true); } catch { /* best-effort */ }
    }

    [TestMethod]
    public async Task Verify_ReportsChecksumAndProvenanceDistinctly_ProvenanceIsNull()
    {
        await WriteBundleWithOneArtifact();
        var verifier = new ResearchEvidenceVerifier();

        var result = await verifier.VerifyAsync(bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        BundleVerificationResult data = result.Data!;
        Assert.AreEqual(data.Verified, data.ChecksumVerified,
            "ChecksumVerified is the integrity property; it aliases the legacy Verified flag.");
        Assert.IsNull(data.ProvenanceVerified,
            "Authenticated provenance is not implemented in v0.1; it must be reported as null, not false.");
    }

    [TestMethod]
    public async Task Verify_ExtraFileOnDisk_IsReportedInExtraFiles_NotInFilesList()
    {
        await WriteBundleWithOneArtifact();
        File.WriteAllText(Path.Combine(bundleRoot, "notes.md"), "post-commit annotation");
        var verifier = new ResearchEvidenceVerifier();

        var result = await verifier.VerifyAsync(bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        BundleVerificationResult data = result.Data!;
        Assert.IsTrue(data.ExtraFiles.Any(p => p.EndsWith("notes.md", StringComparison.Ordinal)),
            "Extra files must be enumerated distinctly in ExtraFiles.");
        Assert.IsFalse(data.Files.Any(f => f.RelativePath.EndsWith("notes.md", StringComparison.Ordinal)),
            "An extra file is never a listed check — it has no expected hash.");
        Assert.IsTrue(data.ChecksumVerified,
            "Extras are not integrity violations; they are legitimate post-commit annotations.");
    }

    [TestMethod]
    public async Task Verify_WritingSidecar_IsReportedInIncompleteFiles_DistinctlyFromExtras()
    {
        await WriteBundleWithOneArtifact();
        File.WriteAllText(Path.Combine(bundleRoot, "aborted.bin.writing"), "crashed mid-write");
        var verifier = new ResearchEvidenceVerifier();

        var result = await verifier.VerifyAsync(bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        BundleVerificationResult data = result.Data!;
        Assert.IsTrue(data.IncompleteFiles.Any(p => p.EndsWith("aborted.bin.writing", StringComparison.Ordinal)),
            "Incomplete writes must surface as IncompleteFiles, never as ExtraFiles.");
        Assert.IsFalse(data.ExtraFiles.Any(p => p.EndsWith(".writing", StringComparison.Ordinal)),
            "A .writing sidecar is incomplete, not extra.");
        Assert.IsFalse(data.ChecksumVerified,
            "An incomplete sidecar means the bundle was interrupted — integrity cannot be claimed.");
    }

    private async Task WriteBundleWithOneArtifact()
    {
        string artifactsDir = Path.Combine(bundleRoot, "artifacts", "hash-metadata");
        Directory.CreateDirectory(artifactsDir);
        string artifactPath = Path.Combine(artifactsDir, "result.json");
        byte[] payload = Encoding.UTF8.GetBytes("{\"ok\":true}");
        await File.WriteAllBytesAsync(artifactPath, payload);

        var completion = new ResearchRunCompletion(
            RunId: "r-" + Guid.NewGuid().ToString("N")[..8],
            FinalState: RunState.Completed,
            AdapterRecords:
            [
                new AdapterRunRecord(
                    AdapterId: "hash-metadata",
                    Metadata: new ToolMetadata("hash-metadata", "Hash Metadata", "0.1.0", "host", null, null, []),
                    PhaseRecords: [new AdapterPhaseRecord("run", "hash", true, null, null, null)]),
            ]);
        var writer = new ResearchEvidenceBundleWriter();
        var write = await writer.FinalizeAsync(bundleRoot, completion, CancellationToken.None);
        Assert.IsTrue(write.Success, write.Error);
    }
}
