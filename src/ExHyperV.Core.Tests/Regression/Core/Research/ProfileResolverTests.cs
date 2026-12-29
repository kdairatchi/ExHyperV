using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// Pins the composition contract: <c>extends</c> chains, deep-merge for
/// objects, append + replace semantics for arrays, cycle detection,
/// stable canonical hash.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ProfileResolverTests
{
    private const string ZeroSha256 =
        "0000000000000000000000000000000000000000000000000000000000000000";

    [TestMethod]
    public async Task Resolve_LeafWithoutExtends_Succeeds()
    {
        InMemoryStore store = new();
        store.Add("leaf", BuildLeaf("leaf"));
        ProfileResolver resolver = new(store);

        ApiResponse<ResolvedProfile> result = await resolver.ResolveAsync("leaf");

        Assert.IsTrue(result.Success, result.Error);
        Assert.IsNotNull(result.Data);
        Assert.AreEqual("leaf", result.Data!.Profile.Id);
        CollectionAssert.AreEqual(new[] { "leaf" }, result.Data.ExtendsChain.ToArray());
        Assert.IsTrue(result.Data.Sha256.Length == 64);
    }

    [TestMethod]
    public async Task Resolve_ChildScalar_OverridesParent()
    {
        InMemoryStore store = new();
        store.Add("parent", BuildLeaf("parent"));
        store.Add("child", BuildChild("child", @"{""extends"":""parent"",""name"":""Child Name""}"));
        ProfileResolver resolver = new(store);

        ApiResponse<ResolvedProfile> result = await resolver.ResolveAsync("child");

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual("child", result.Data!.Profile.Id);
        Assert.AreEqual("Child Name", result.Data.Profile.Name);
        CollectionAssert.AreEqual(new[] { "parent", "child" }, result.Data.ExtendsChain.ToArray());
    }

    [TestMethod]
    public async Task Resolve_ChildArray_AppendsToParent()
    {
        InMemoryStore store = new();
        store.Add("parent", BuildLeaf("parent"));
        store.Add("child", BuildChild("child",
            @"{""extends"":""parent"",""tools"":[{""adapter"":""extra"",""version"":""1.0.0"",""side"":""host""}]}"));
        ProfileResolver resolver = new(store);

        ApiResponse<ResolvedProfile> result = await resolver.ResolveAsync("child");

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(2, result.Data!.Profile.Tools!.Count,
            "Child's tool appends to parent's tool list by default (no replace marker).");
        Assert.AreEqual("noop", result.Data.Profile.Tools[0].Adapter);
        Assert.AreEqual("extra", result.Data.Profile.Tools[1].Adapter);
    }

    [TestMethod]
    public async Task Resolve_ReplaceMarker_WipesParentArray()
    {
        InMemoryStore store = new();
        store.Add("parent", BuildLeaf("parent"));
        store.Add("child", BuildChild("child",
            @"{""extends"":""parent"",""tools"":[{""replace"":true,""adapter"":""only"",""version"":""1.0.0"",""side"":""host""}]}"));
        ProfileResolver resolver = new(store);

        ApiResponse<ResolvedProfile> result = await resolver.ResolveAsync("child");

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(1, result.Data!.Profile.Tools!.Count,
            "replace:true in any child array element discards the parent array.");
        Assert.AreEqual("only", result.Data.Profile.Tools[0].Adapter);
    }

    [TestMethod]
    public async Task Resolve_DeepMergesNestedObjects()
    {
        InMemoryStore store = new();
        store.Add("parent", BuildLeaf("parent"));
        store.Add("child", BuildChild("child", @"{""extends"":""parent"",""baseImage"":{""sha256"":""" + new string('f', 64) + @"""}}"));
        ProfileResolver resolver = new(store);

        ApiResponse<ResolvedProfile> result = await resolver.ResolveAsync("child");

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual("img-x", result.Data!.Profile.BaseImage!.Id,
            "Parent's baseImage.id must survive — only the overridden property should change.");
        Assert.AreEqual(new string('f', 64), result.Data.Profile.BaseImage.Sha256);
    }

    [TestMethod]
    public async Task Resolve_CircularExtends_FailsWithCycleCode()
    {
        InMemoryStore store = new();
        store.Add("a", BuildChild("a", @"{""extends"":""b""}"));
        store.Add("b", BuildChild("b", @"{""extends"":""a""}"));
        ProfileResolver resolver = new(store);

        ApiResponse<ResolvedProfile> result = await resolver.ResolveAsync("a");

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "profile.extends.cycle");
    }

    [TestMethod]
    public async Task Resolve_MissingParent_FailsWithNotFound()
    {
        InMemoryStore store = new();
        store.Add("child", BuildChild("child", @"{""extends"":""nonexistent""}"));
        ProfileResolver resolver = new(store);

        ApiResponse<ResolvedProfile> result = await resolver.ResolveAsync("child");

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error!, "profile.notFound");
    }

    [TestMethod]
    public async Task Resolve_SameTree_ProducesSameHash()
    {
        InMemoryStore store = new();
        store.Add("leaf", BuildLeaf("leaf"));
        ProfileResolver resolver = new(store);

        ApiResponse<ResolvedProfile> a = await resolver.ResolveAsync("leaf");
        ApiResponse<ResolvedProfile> b = await resolver.ResolveAsync("leaf");

        Assert.IsTrue(a.Success && b.Success);
        Assert.AreEqual(a.Data!.Sha256, b.Data!.Sha256,
            "Canonical hash must be stable across repeated resolutions of the same tree.");
    }

    [TestMethod]
    public async Task Resolve_EmptyId_FailsInvalidArgument()
    {
        InMemoryStore store = new();
        ProfileResolver resolver = new(store);

        ApiResponse<ResolvedProfile> result = await resolver.ResolveAsync("   ");

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.InvalidArgument, result.ErrorKind);
    }

    [TestMethod]
    public async Task Resolve_ShippedProfileWithBaseImageSentinel_FailsWithSentinelFinding()
    {
        // The shipped windows-binary-triage profile is intentionally invalid
        // out of the box: baseImage.{id,version,sha256} are the REPLACE_ME
        // sentinel. Resolve must fail with the dotted code that tells the
        // researcher exactly which overlay to supply.
        ProfileLoader loader = new();
        ProfileResolver resolver = new(loader);

        ApiResponse<ResolvedProfile> result = await resolver.ResolveAsync("windows-binary-triage");

        Assert.IsFalse(result.Success,
            "Shipped profile must not resolve until baseImage is overlaid.");
        StringAssert.Contains(result.Error!, "profile.baseImage.sha256",
            "Resolver should surface the baseImage sentinel finding.");
    }

    [TestMethod]
    public async Task Resolve_ResolvedProfileFailsValidation_PropagatesValidationError()
    {
        // Child overrides resources.vcpu to a value out of range; deep merge
        // keeps parent's memoryMiB/diskGiB so only vcpu trips.
        InMemoryStore store = new();
        store.Add("parent", BuildLeaf("parent"));
        store.Add("child", BuildChild("child",
            @"{""extends"":""parent"",""resources"":{""vcpu"":0}}"));
        ProfileResolver resolver = new(store);

        ApiResponse<ResolvedProfile> result = await resolver.ResolveAsync("child");

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error!, "profile.resources.vcpu",
            "A resolved profile must still pass validation; the resolver surfaces the validator's first error.");
    }

    private static string BuildLeaf(string id)
    {
        return $$$"""
        {
          "schemaVersion": "0.1.0",
          "id": "{{{id}}}",
          "revision": 1,
          "name": "Leaf {{{id}}}",
          "osFamily": "windows",
          "isolation": { "mode": "offline", "scopeRequired": false },
          "baseImage": {
            "id": "img-x",
            "version": "1.0.0",
            "sha256": "{{{ZeroSha256}}}"
          },
          "resources": { "vcpu": 2, "memoryMiB": 4096, "diskGiB": 40 },
          "integration": {
            "clipboard": false,
            "usb": false,
            "hostMounts": [],
            "passthrough": [],
            "enhancedSession": false
          },
          "confirmations": ["start", "destroy"],
          "tools": [{ "adapter": "noop", "version": "1.0.0", "side": "host" }],
          "steps": [{ "id": "s1", "type": "preflight" }],
          "evidence": { "retentionDays": 30 }
        }
        """;
    }

    // Minimal child profile: just enough to parse, with the overlay on top.
    // All other fields come from the parent through the resolver's extends merge.
    private static string BuildChild(string id, string overlayJson)
    {
        JsonObject overlay = (JsonObject)JsonNode.Parse(overlayJson)!;
        overlay["id"] = id;
        if (overlay["schemaVersion"] is null) overlay["schemaVersion"] = "0.1.0";
        return overlay.ToJsonString();
    }

    private sealed class InMemoryStore : IResearchProfileStore
    {
        private readonly Dictionary<string, string> raw = new(StringComparer.Ordinal);
        private readonly ProfileLoader loader = new();

        public void Add(string id, string json) => raw[id] = json;

        public IReadOnlyList<string> ListIds() => [.. raw.Keys];

        public Task<ApiResponse<Profile>> GetAsync(string id, CancellationToken cancellationToken = default)
        {
            throw new NotImplementedException("Not exercised by the resolver tests.");
        }

        public Task<ApiResponse<Profile>> LoadAsync(Stream source, CancellationToken cancellationToken = default)
            => loader.LoadAsync(source, cancellationToken);

        public Task<ApiResponse<JsonObject>> LoadRawAsync(string id, CancellationToken cancellationToken = default)
        {
            if (!raw.TryGetValue(id, out string? json))
            {
                return Task.FromResult(ApiResponse<JsonObject>.Fail(
                    $"profile.notFound: no profile with id '{id}'.",
                    kind: ApiErrorKind.NotFound));
            }
            JsonObject obj = (JsonObject)JsonNode.Parse(json)!;
            return Task.FromResult(ApiResponse<JsonObject>.Ok(obj));
        }

        public ApiResponse<Profile> Validate(Profile profile) => loader.Validate(profile);

        public ApiResponse<Profile> Validate(Profile profile, ResearchSettings settings) => loader.Validate(profile, settings);

        public IReadOnlyList<ProfileValidationFinding> ValidateAll(Profile profile, ResearchSettings? settings = null)
            => loader.ValidateAll(profile, settings);
    }
}
