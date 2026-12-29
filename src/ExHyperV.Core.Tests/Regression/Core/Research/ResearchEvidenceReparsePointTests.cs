using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core.Research;

/// <summary>
/// T10d — path-link hardening: the writer refuses to commit a bundle whose
/// artifacts/ subtree contains a junction or symlink (which could escape
/// the bundle root); the verifier refuses to attest integrity when the
/// bundle contains the same.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ResearchEvidenceReparsePointTests
{
    private string workspace = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        workspace = Path.Combine(Path.GetTempPath(), "ExHyperV-Evidence-Reparse", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspace);
    }

    [TestCleanup]
    public void Teardown()
    {
        try { SafeDeleteTree(workspace); } catch { /* best-effort */ }
    }

    [TestMethod]
    public async Task Writer_RefusesToCommit_WhenArtifactsSubtreeContainsAJunction()
    {
        string bundleRoot = Path.Combine(workspace, "bundle");
        string adapterDir = Path.Combine(bundleRoot, "artifacts", "hash-metadata");
        Directory.CreateDirectory(adapterDir);
        File.WriteAllText(Path.Combine(adapterDir, "result.json"), "{}");

        string outside = Path.Combine(workspace, "outside-of-bundle");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "attacker-controlled");

        string junction = Path.Combine(adapterDir, "linked-outside");
        if (!TryCreateJunction(junction, outside))
            Assert.Inconclusive("Cannot create directory junctions on this host.");

        var writer = new ResearchEvidenceBundleWriter();
        var completion = new ResearchRunCompletion(
            RunId: "r-reparse",
            FinalState: RunState.Completed,
            AdapterRecords:
            [
                new AdapterRunRecord(
                    AdapterId: "hash-metadata",
                    Metadata: new ToolMetadata("hash-metadata", "Hash Metadata", "0.1.0", "host", null, null, []),
                    PhaseRecords: [new AdapterPhaseRecord("run", "hash", true, null, null, null)]),
            ]);

        var result = await writer.FinalizeAsync(bundleRoot, completion, CancellationToken.None);

        Assert.IsFalse(result.Success, "Writer must refuse an artifacts subtree that contains a reparse point.");
        Assert.AreEqual(ApiErrorKind.InvalidArgument, result.ErrorKind);
        StringAssert.Contains(result.Error!, "bundle.writer.artifact.unsafeLink");
        Assert.IsFalse(File.Exists(Path.Combine(bundleRoot, ResearchEvidenceBundleWriter.ManifestSha256FileName)),
            "No commit marker when the writer refused.");
    }

    [TestMethod]
    public async Task Verifier_FlagsReparsePoint_AsIntegrityError_NotAsExtra()
    {
        // Commit a clean bundle first, then introduce a junction post-commit.
        // The researcher's clean commit is unchanged; verification must still
        // refuse to attest integrity for a bundle containing a reparse point.
        string bundleRoot = Path.Combine(workspace, "bundle");
        string adapterDir = Path.Combine(bundleRoot, "artifacts", "hash-metadata");
        Directory.CreateDirectory(adapterDir);
        File.WriteAllText(Path.Combine(adapterDir, "result.json"), "{\"v\":1}");

        var writer = new ResearchEvidenceBundleWriter();
        var completion = new ResearchRunCompletion(
            RunId: "r-reparse-verify",
            FinalState: RunState.Completed,
            AdapterRecords:
            [
                new AdapterRunRecord(
                    AdapterId: "hash-metadata",
                    Metadata: new ToolMetadata("hash-metadata", "Hash Metadata", "0.1.0", "host", null, null, []),
                    PhaseRecords: [new AdapterPhaseRecord("run", "hash", true, null, null, null)]),
            ]);
        var commit = await writer.FinalizeAsync(bundleRoot, completion, CancellationToken.None);
        Assert.IsTrue(commit.Success, commit.Error);

        string outside = Path.Combine(workspace, "outside-of-bundle");
        Directory.CreateDirectory(outside);
        string junction = Path.Combine(adapterDir, "injected-link");
        if (!TryCreateJunction(junction, outside))
            Assert.Inconclusive("Cannot create directory junctions on this host.");

        var verifier = new ResearchEvidenceVerifier();
        var result = await verifier.VerifyAsync(bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        BundleVerificationResult data = result.Data!;
        Assert.IsFalse(data.ChecksumVerified,
            "A bundle containing a reparse point cannot be integrity-verified.");
        Assert.IsTrue(data.Problems.Any(p => p.Code == "bundle.unsafeLink"),
            "Verifier must raise bundle.unsafeLink for the injected junction.");
        Assert.IsFalse(data.ExtraFiles.Any(p => p.Contains("injected-link", StringComparison.Ordinal)),
            "A reparse point is a security finding, not a benign extra.");
    }

    private static bool TryCreateJunction(string junctionPath, string targetPath)
    {
        try
        {
            var psi = new ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.ArgumentList.Add("/c");
            psi.ArgumentList.Add("mklink");
            psi.ArgumentList.Add("/J");
            psi.ArgumentList.Add(junctionPath);
            psi.ArgumentList.Add(targetPath);
            using var proc = Process.Start(psi)!;
            proc.WaitForExit();
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void SafeDeleteTree(string root)
    {
        if (!Directory.Exists(root)) return;
        foreach (string sub in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
                     .OrderByDescending(p => p.Length))
        {
            if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0)
                Directory.Delete(sub, recursive: false);
        }
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            Directory.Delete(root, recursive: false);
        else
            Directory.Delete(root, recursive: true);
    }
}
