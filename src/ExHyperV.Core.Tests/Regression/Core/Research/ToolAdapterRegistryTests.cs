using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// T08 — ToolAdapterRegistry: lookup by id, metadata enumeration, duplicate-id guard.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ToolAdapterRegistryTests
{
    [TestMethod]
    public void Resolve_Known_ReturnsAdapter()
    {
        var hash = new HashMetadataAdapter();
        var registry = new ToolAdapterRegistry([hash]);

        var result = registry.Resolve("hash-metadata");

        Assert.IsTrue(result.Success);
        Assert.AreSame(hash, result.Data);
    }

    [TestMethod]
    public void Resolve_UnknownId_FailsWithNotFound()
    {
        var registry = new ToolAdapterRegistry([new HashMetadataAdapter()]);

        var result = registry.Resolve("ghost-tool");

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.NotFound, result.ErrorKind);
        StringAssert.Contains(result.Error!, "adapter.registry.notFound");
        StringAssert.Contains(result.Error!, "hash-metadata");
    }

    [TestMethod]
    public void Resolve_EmptyId_FailsWithInvalidArgument()
    {
        var registry = new ToolAdapterRegistry([new HashMetadataAdapter()]);

        var result = registry.Resolve("");

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.InvalidArgument, result.ErrorKind);
    }

    [TestMethod]
    public void ListMetadata_IncludesHashMetadata_InRegistrationOrder()
    {
        var one = new RecordingAdapter("alpha");
        var two = new HashMetadataAdapter();
        var registry = new ToolAdapterRegistry([one, two]);

        var ids = registry.ListMetadata().Select(m => m.Id).ToArray();

        CollectionAssert.AreEqual(new[] { "alpha", "hash-metadata" }, ids);
    }

    [TestMethod]
    public void Ctor_DuplicateIds_ThrowsArgumentException()
    {
        var a = new RecordingAdapter("hash-metadata");
        var b = new HashMetadataAdapter();

        var ex = Assert.ThrowsExactly<ArgumentException>(() => new ToolAdapterRegistry([a, b]));
        StringAssert.Contains(ex.Message, "registry.duplicate");
    }

    private sealed class RecordingAdapter : IToolAdapter
    {
        public RecordingAdapter(string id)
        {
            Metadata = new ToolMetadata(
                Id: id,
                DisplayName: id,
                Version: "0.0.0",
                Side: "host",
                License: null,
                Verification: null,
                Capabilities: []);
        }

        public ToolMetadata Metadata { get; }

        public Task<ApiResponse<AdapterPreflightResult>> PreflightAsync(AdapterInput input, CancellationToken cancellationToken)
            => Task.FromResult(ApiResponse<AdapterPreflightResult>.Ok(new AdapterPreflightResult(true, [])));
        public Task<ApiResponse<AdapterOutput>> RunAsync(AdapterInput input, string runDir, CancellationToken cancellationToken)
            => Task.FromResult(ApiResponse<AdapterOutput>.Ok(AdapterOutput.Empty));
        public Task<ApiResponse<AdapterOutput>> CollectAsync(AdapterOutput runOutput, string runDir, CancellationToken cancellationToken)
            => Task.FromResult(ApiResponse<AdapterOutput>.Ok(runOutput));
        public Task<ApiResponse<AdapterOutput>> SanitizeAsync(AdapterOutput artifacts, string runDir, CancellationToken cancellationToken)
            => Task.FromResult(ApiResponse<AdapterOutput>.Ok(artifacts));
        public Task<ApiResponse> CleanupAsync(string runDir, CancellationToken cancellationToken)
            => Task.FromResult(ApiResponse.Ok());
    }
}
