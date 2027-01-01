using System;
using System.Collections.Generic;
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

    [TestMethod]
    [DataRow("completion.json")]
    [DataRow("logs/fixture.txt")]
    public async Task Writer_RefusesLinkedFileBeforePublishing(string relative)
    {
        string bundle = Directory.CreateDirectory(Path.Combine(workspace, "bundle")).FullName;
        CreateLinkedFile(bundle, relative);
        List<string> opened = [];
        var writer = new ResearchEvidenceBundleWriter(enumerate: null, openFile: path =>
        {
            opened.Add(path);
            return File.OpenRead(path);
        });

        var result = await writer.FinalizeAsync(bundle,
            ResearchEvidenceBundleWriterTests.BuildCompletion("r", RunState.Completed, "noop"), CancellationToken.None);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error!, "bundle.unsafeLink");
        Assert.IsEmpty(opened);
        Assert.IsFalse(File.Exists(Path.Combine(bundle, ResearchEvidenceBundleWriter.ManifestSha256FileName)));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("artifacts")]
    public async Task Writer_RefusesLinkedBundleDirectoryBeforePublishing(string relative)
    {
        string bundle = Path.Combine(workspace, "bundle");
        string target = Directory.CreateDirectory(Path.Combine(workspace, "target")).FullName;
        if (relative.Length > 0) Directory.CreateDirectory(bundle);
        if (!TryCreateJunction(Path.Combine(bundle, relative), target))
            Assert.Inconclusive("Cannot create directory junctions on this host.");
        var writer = new ResearchEvidenceBundleWriter();

        var result = await writer.FinalizeAsync(bundle,
            ResearchEvidenceBundleWriterTests.BuildCompletion("r", RunState.Completed, "noop"), CancellationToken.None);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error!, "bundle.unsafeLink");
        Assert.IsFalse(File.Exists(Path.Combine(target, ResearchEvidenceBundleWriter.ManifestSha256FileName)));
    }

    [TestMethod]
    [DataRow("fixture.txt")]
    [DataRow("logs/fixture.txt")]
    public async Task Verifier_RefusesListedLinkBeforeProbingOrOpeningIt(string relative)
    {
        string bundle = Directory.CreateDirectory(Path.Combine(workspace, "bundle")).FullName;
        CreateLinkedFile(bundle, relative);
        const string hash = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
        await File.WriteAllTextAsync(Path.Combine(bundle, "manifest.sha256"), $"{hash}  {relative}");
        var verifier = new ResearchEvidenceVerifier(
            _ => throw new AssertFailedException("A linked manifest entry reached the existence probe."),
            _ => throw new AssertFailedException("A linked manifest entry reached the hash open."));

        var result = await verifier.VerifyAsync(bundle, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.IsFalse(result.Data!.ChecksumVerified);
        Assert.IsTrue(result.Data.Problems.Any(p => p.Code == "bundle.unsafeLink"));
        Assert.IsEmpty(result.Data.Files);
    }

    [TestMethod]
    public async Task CompletionStore_RefusesLinkedCompletion()
    {
        const string runId = "fixture";
        string bundle = Directory.CreateDirectory(Path.Combine(workspace, runId)).FullName;
        CreateLinkedFile(bundle, ResearchCompletionStore.CompletionFileName);
        var store = new ResearchCompletionStore(ResearchSettings.Default with
        {
            Paths = PathConfig.Default with { Evidence = workspace },
        });

        var result = await store.GetAsync(runId);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error!, "bundle.unsafeLink");
    }

    [TestMethod]
    public async Task Writer_DoesNotDescendIntoJunctionLoop()
    {
        string bundle = Directory.CreateDirectory(Path.Combine(workspace, "bundle")).FullName;
        string artifacts = Directory.CreateDirectory(Path.Combine(bundle, "artifacts")).FullName;
        string junction = Path.Combine(artifacts, "loop");
        if (!TryCreateJunction(junction, artifacts))
            Assert.Inconclusive("Cannot create directory junctions on this host.");

        List<string> visited = [];
        var writer = new ResearchEvidenceBundleWriter(path =>
        {
            visited.Add(path);
            if (string.Equals(path, junction, StringComparison.OrdinalIgnoreCase))
                Assert.Fail("The walker must not enumerate a linked directory.");
            return Directory.EnumerateFileSystemEntries(path);
        });

        var result = await writer.FinalizeAsync(bundle,
            ResearchEvidenceBundleWriterTests.BuildCompletion("r", RunState.Completed, "noop"), CancellationToken.None);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error!, "bundle.unsafeLink");
        CollectionAssert.AreEqual(new[] { bundle, artifacts }, visited);
    }

    [TestMethod]
    public async Task Writer_AcceptsNormalDeepTree()
    {
        string bundle = Path.Combine(workspace, "bundle");
        string nested = Directory.CreateDirectory(Path.Combine(bundle, "artifacts", "noop", "nested", "deep")).FullName;
        await File.WriteAllTextAsync(Path.Combine(nested, "fixture.txt"), "abc");
        var writer = new ResearchEvidenceBundleWriter();

        var commit = await writer.FinalizeAsync(bundle,
            ResearchEvidenceBundleWriterTests.BuildCompletion("r", RunState.Completed, "noop"), CancellationToken.None);
        var verify = await new ResearchEvidenceVerifier().VerifyAsync(bundle, CancellationToken.None);

        Assert.IsTrue(commit.Success, commit.Error);
        Assert.IsTrue(verify.Success, verify.Error);
        Assert.IsTrue(verify.Data!.ChecksumVerified);
        Assert.IsTrue(verify.Data.Files.Any(f => f.RelativePath == "artifacts/noop/nested/deep/fixture.txt"));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Writer_RefusesIncompleteInventoryWithoutCleaningOrPublishing(bool cancel)
    {
        string bundle = Directory.CreateDirectory(Path.Combine(workspace, "bundle")).FullName;
        string sidecar = Path.Combine(bundle, "previous.writing");
        await File.WriteAllTextAsync(sidecar, "prior attempt");
        using var cancellation = new CancellationTokenSource();
        var writer = new ResearchEvidenceBundleWriter(path =>
        {
            if (!cancel) throw new UnauthorizedAccessException(path);
            cancellation.Cancel();
            return Directory.EnumerateFileSystemEntries(path);
        });
        var completion = ResearchEvidenceBundleWriterTests.BuildCompletion("r", RunState.Completed, "noop");

        if (cancel)
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => writer.FinalizeAsync(bundle, completion, cancellation.Token));
        else
            Assert.IsFalse((await writer.FinalizeAsync(bundle, completion, cancellation.Token)).Success);

        Assert.AreEqual("prior attempt", await File.ReadAllTextAsync(sidecar));
        Assert.IsFalse(File.Exists(Path.Combine(bundle, ResearchEvidenceBundleWriter.ManifestSha256FileName)));
    }

    private void CreateLinkedFile(string bundle, string relative)
    {
        string target = Path.Combine(workspace, "target.txt");
        File.WriteAllText(target, "abc");
        string link = Path.Combine(bundle, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        try { File.CreateSymbolicLink(link, target); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Assert.Inconclusive($"Cannot create file symbolic links on this host. {ex.Message}");
        }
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
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) == 0)
        {
            foreach (string sub in Directory.EnumerateDirectories(root))
                SafeDeleteTree(sub);
            foreach (string file in Directory.EnumerateFiles(root))
                File.Delete(file);
        }
        Directory.Delete(root, recursive: false);
    }
}
