using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// AllowedValues extends the enum member sets. A profile that uses a
/// custom step type (e.g. <c>probe</c>) fails under defaults and passes
/// when the custom value is added to the allowed set.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class AllowedValuesTests
{
    [TestMethod]
    public void CustomStepType_FailsUnderDefaultAllowedValues()
    {
        Profile profile = BuildProfile(stepType: "probe");
        ProfileLoader loader = new();

        ApiResponse<Profile> result = loader.Validate(profile);

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "profile.steps.item.type.enum");
    }

    [TestMethod]
    public void CustomStepType_PassesWhenPolicyExtendsAllowedSet()
    {
        Profile profile = BuildProfile(stepType: "probe");
        ResearchSettings settings = ResearchSettings.Default with
        {
            Enums = AllowedValues.Default with
            {
                StepType = ["preflight", "provision", "run", "collect", "sanitize", "reset", "manual", "probe"],
            },
        };
        ProfileLoader loader = new();

        ApiResponse<Profile> result = loader.Validate(profile, settings);

        Assert.IsTrue(result.Success, result.Error);
    }

    [TestMethod]
    public void CustomOsFamily_PassesWhenPolicyExtendsAllowedSet()
    {
        Profile profile = BuildProfile(osFamily: "macos");
        ResearchSettings settings = ResearchSettings.Default with
        {
            Enums = AllowedValues.Default with
            {
                OsFamily = ["windows", "linux", "any", "macos"],
            },
        };
        ProfileLoader loader = new();

        ApiResponse<Profile> result = loader.Validate(profile, settings);

        Assert.IsTrue(result.Success, result.Error);
    }

    [TestMethod]
    public void TightenedAllowedSet_RejectsPreviouslyValidValue()
    {
        Profile profile = BuildProfile(osFamily: "linux");
        ResearchSettings settings = ResearchSettings.Default with
        {
            Enums = AllowedValues.Default with
            {
                OsFamily = ["windows"], // tighten — linux no longer allowed
            },
        };
        ProfileLoader loader = new();

        ApiResponse<Profile> result = loader.Validate(profile, settings);

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "profile.osFamily.enum");
    }

    private static Profile BuildProfile(string stepType = "preflight", string osFamily = "windows")
    {
        return new Profile
        {
            SchemaVersion = "0.1.0",
            Id = "allowed-values-fixture",
            Revision = 1,
            Name = "AllowedValues Fixture",
            OsFamily = osFamily,
            Isolation = new ProfileIsolation { Mode = "offline", ScopeRequired = false },
            BaseImage = new ProfileBaseImage
            {
                Id = "img-x",
                Version = "1.0.0",
                Sha256 = new string('0', 64),
            },
            Resources = new ProfileResources { Vcpu = 2, MemoryMiB = 4096, DiskGiB = 40 },
            Integration = new ProfileIntegration
            {
                Clipboard = false,
                Usb = false,
                HostMounts = [],
                Passthrough = [],
                EnhancedSession = false,
            },
            Confirmations = ["start", "destroy"],
            Tools = [new ProfileTool { Adapter = "noop", Version = "1.0.0", Side = "host" }],
            Steps = [new ProfileStep { Id = "s1", Type = stepType }],
            Evidence = new ProfileEvidence { RetentionDays = 30 },
        };
    }
}
