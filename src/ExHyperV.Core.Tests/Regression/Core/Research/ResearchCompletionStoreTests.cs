using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

[TestClass]
[TestCategory("Regression")]
public sealed class ResearchCompletionStoreTests
{
    private const string RunId = "completion-fixture";
    private string root = string.Empty;
    private string bundle = string.Empty;
    private string manifest = string.Empty;
    private ResearchSettings settings = ResearchSettings.Default;

    [TestInitialize]
    public void Initialize()
    {
        root = Path.Combine(Path.GetTempPath(), "ExHyperV-CompletionTests", Guid.NewGuid().ToString("N"));
        bundle = Directory.CreateDirectory(Path.Combine(root, RunId)).FullName;
        manifest = Path.Combine(bundle, ResearchCompletionStore.CompletionFileName);
        settings = ResearchSettings.Default with { Paths = PathConfig.Default with { Evidence = root } };
    }

    [TestCleanup]
    public void Cleanup()
    {
        Directory.Delete(root, recursive: true);
    }

    [TestMethod]
    public async Task Save_SecondPayloadIsRefusedAndFirstBytesRemain()
    {
        var store = new ResearchCompletionStore(settings);
        var first = await store.SaveAsync(RunId, Completion(RunState.Completed));
        Assert.IsTrue(first.Success, first.Error);
        byte[] bytes = await File.ReadAllBytesAsync(manifest);

        var repeat = await store.SaveAsync(RunId, Completion(RunState.Errored));

        AssertConflict(repeat);
        CollectionAssert.AreEqual(bytes, await File.ReadAllBytesAsync(manifest));
        Assert.AreEqual(RunState.Completed, (await store.GetAsync(RunId)).Data!.FinalState);
        CollectionAssert.AreEqual(new[] { manifest }, Directory.GetFileSystemEntries(bundle));
    }

    [TestMethod]
    public async Task Save_CommitMarkerRefusesEvenFirstCompletion()
    {
        string marker = Path.Combine(bundle, ResearchEvidenceBundleWriter.ManifestSha256FileName);
        await File.WriteAllTextAsync(marker, "");
        var store = new ResearchCompletionStore(settings);

        var response = await store.SaveAsync(RunId, Completion(RunState.Completed));

        AssertConflict(response);
        CollectionAssert.AreEqual(new[] { marker }, Directory.GetFileSystemEntries(bundle));
    }

    [TestMethod]
    public async Task Save_PublicationFailureRemovesOnlyItsStagingFile()
    {
        Directory.CreateDirectory(manifest);
        string sentinel = Path.Combine(manifest, "original");
        await File.WriteAllTextAsync(sentinel, "keep");
        var store = new ResearchCompletionStore(settings);

        var result = await store.SaveAsync(RunId, Completion(RunState.Completed));

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error, "completion.store.save.failed");
        Assert.AreEqual("keep", await File.ReadAllTextAsync(sentinel));
        CollectionAssert.AreEqual(new[] { manifest }, Directory.GetFileSystemEntries(bundle));
    }

    [TestMethod]
    public async Task Save_ParallelStoresPublishExactlyOneCompletion()
    {
        var left = new ResearchCompletionStore(settings);
        var right = new ResearchCompletionStore(settings);
        ApiResponse[] results = await Task.WhenAll(
            left.SaveAsync(RunId, Completion(RunState.Completed)),
            right.SaveAsync(RunId, Completion(RunState.Errored)));

        Assert.AreEqual(1, results.Count(r => r.Success));
        AssertConflict(results.Single(r => !r.Success));
        var stored = (await left.GetAsync(RunId)).Data!;
        Assert.AreEqual(results[0].Success ? RunState.Completed : RunState.Errored, stored.FinalState);
        CollectionAssert.AreEqual(new[] { manifest }, Directory.GetFileSystemEntries(bundle));
    }

    private static ResearchRunCompletion Completion(RunState state) => new(RunId, state, []);

    private static void AssertConflict(ApiResponse result)
    {
        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.Conflict, result.ErrorKind);
        StringAssert.Contains(result.Error, "completion.alreadyPublished");
    }
}
