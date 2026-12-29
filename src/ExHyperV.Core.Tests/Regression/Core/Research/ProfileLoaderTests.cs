using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

[TestClass]
[TestCategory("Regression")]
public sealed class ProfileLoaderTests
{
    private const string FixturePrefix = "ExHyperV.Research.Tests.Fixtures.";
    private const string BuiltInProfileId = "windows-binary-triage";

    [TestMethod]
    public void ListIds_ContainsBothOfflineAndNetworkedVariants()
    {
        ProfileLoader loader = new();
        string[] ids = [.. loader.ListIds()];
        CollectionAssert.Contains(ids, BuiltInProfileId,
            $"Built-in profile '{BuiltInProfileId}' must be discoverable via ListIds.");
        CollectionAssert.Contains(ids, BuiltInProfileId + "-networked",
            "Networked built-in variant must ship alongside the offline one (customisability — do not gate the mode behind an overlay-only path).");
    }

    [TestMethod]
    public async Task BuiltInNetworkedVariant_FailsSentinelValidation()
    {
        // Networked variant must be gated by the same sentinel rule: no profile
        // ever points at a nonexistent image regardless of isolation mode.
        ProfileLoader loader = new();
        ApiResponse<Profile> response = await loader.GetAsync(BuiltInProfileId + "-networked");

        Assert.IsFalse(response.Success);
        Assert.AreEqual(ApiErrorKind.InvalidArgument, response.ErrorKind);
        StringAssert.StartsWith(response.Error, "profile.baseImage.sha256.pattern:");
    }

    [TestMethod]
    public async Task BuiltInWindowsBinaryTriage_FailsSentinelValidation()
    {
        // The built-in ships with baseImage.sha256 = "REPLACE_ME" on purpose:
        // loading it must FAIL with profile.baseImage.sha256.pattern so no test
        // or caller ever passes against a nonexistent image. Overlay with a real
        // sha256 flips this to success.
        ProfileLoader loader = new();
        ApiResponse<Profile> response = await loader.GetAsync(BuiltInProfileId);

        Assert.IsFalse(response.Success,
            "Built-in windows-binary-triage profile must fail validation while baseImage.sha256 is the REPLACE_ME sentinel.");
        Assert.AreEqual(ApiErrorKind.InvalidArgument, response.ErrorKind);
        StringAssert.StartsWith(response.Error, "profile.baseImage.sha256.pattern:",
            $"Expected sentinel rejection code; actual message: '{response.Error}'.");
    }

    [TestMethod]
    public async Task ValidOffline_Succeeds()
    {
        ProfileLoader loader = new();
        await using Stream stream = OpenFixture("valid-offline");
        ApiResponse<Profile> response = await loader.LoadAsync(stream);

        Assert.IsTrue(response.Success, $"Expected success, got: {response.Error}");
        Assert.IsTrue(response.HasData);
        Assert.AreEqual("valid-offline", response.Data!.Id);
        Assert.AreEqual("0.1.0", response.Data.SchemaVersion);
        Assert.AreEqual("offline", response.Data.Isolation.Mode);
        Assert.AreEqual(2, response.Data.Resources.Vcpu);
        Assert.AreEqual(2048, response.Data.Resources.MemoryMiB);
        Assert.AreEqual(32, response.Data.Resources.DiskGiB);
    }

    [TestMethod]
    public async Task GetAsync_UnknownId_FailsNotFound()
    {
        ProfileLoader loader = new();
        ApiResponse<Profile> response = await loader.GetAsync("never-shipped-this-one");

        Assert.IsFalse(response.Success);
        Assert.AreEqual(ApiErrorKind.NotFound, response.ErrorKind);
        StringAssert.StartsWith(response.Error, "profile.notFound:");
    }

    [TestMethod]
    public async Task GetAsync_EmptyId_FailsInvalidArgument()
    {
        ProfileLoader loader = new();
        ApiResponse<Profile> response = await loader.GetAsync(string.Empty);

        Assert.IsFalse(response.Success);
        Assert.AreEqual(ApiErrorKind.InvalidArgument, response.ErrorKind);
    }

    [TestMethod]
    [DataRow("missing-schema-version", "profile.schemaVersion.unsupported", ApiErrorKind.Unsupported)]
    [DataRow("unknown-schema-version", "profile.schemaVersion.unsupported", ApiErrorKind.Unsupported)]
    [DataRow("bad-id", "profile.id.pattern", ApiErrorKind.InvalidArgument)]
    [DataRow("bad-sha256-length", "profile.baseImage.sha256.pattern", ApiErrorKind.InvalidArgument)]
    [DataRow("bad-sha256-sentinel", "profile.baseImage.sha256.pattern", ApiErrorKind.InvalidArgument)]
    [DataRow("offline-with-clipboard", "profile.integration.clipboard.offlineConst", ApiErrorKind.InvalidArgument)]
    [DataRow("networked-without-confirmation", "profile.confirmations.networkRequired", ApiErrorKind.InvalidArgument)]
    [DataRow("negative-revision", "profile.revision.minimum", ApiErrorKind.InvalidArgument)]
    [DataRow("bad-step-type", "profile.steps.item.type.enum", ApiErrorKind.InvalidArgument)]
    public async Task Fixture_Fails_WithExpectedCode(string fixtureName, string expectedCode, ApiErrorKind expectedKind)
    {
        ProfileLoader loader = new();
        await using Stream stream = OpenFixture(fixtureName);
        ApiResponse<Profile> response = await loader.LoadAsync(stream);

        Assert.IsFalse(response.Success, $"Fixture '{fixtureName}' unexpectedly validated. Message: {response.Error}");
        Assert.AreEqual(expectedKind, response.ErrorKind,
            $"Fixture '{fixtureName}' kind mismatch. Message: {response.Error}");
        StringAssert.StartsWith(response.Error, expectedCode + ":",
            $"Fixture '{fixtureName}' did not surface expected code '{expectedCode}'. Actual: {response.Error}");
    }

    [TestMethod]
    public async Task MalformedJson_FailsInvalidArgument()
    {
        ProfileLoader loader = new();
        await using MemoryStream stream = new("{ not valid json"u8.ToArray());
        ApiResponse<Profile> response = await loader.LoadAsync(stream);

        Assert.IsFalse(response.Success);
        Assert.AreEqual(ApiErrorKind.InvalidArgument, response.ErrorKind);
        StringAssert.StartsWith(response.Error, "profile.json.malformed:");
    }

    private static Stream OpenFixture(string fixtureName)
    {
        string resourceName = FixturePrefix + fixtureName + ".profile.json";
        Stream? stream = typeof(ProfileLoaderTests).Assembly.GetManifestResourceStream(resourceName);
        Assert.IsNotNull(stream, $"Fixture resource not embedded: {resourceName}");
        return stream;
    }
}
