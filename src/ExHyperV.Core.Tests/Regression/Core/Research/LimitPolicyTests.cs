using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// LimitPolicy raises/lowers numeric bounds. Profile that fails under defaults
/// must pass under a policy that widens the ceiling.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class LimitPolicyTests
{
    [TestMethod]
    public void Memory_AboveDefaultCeiling_FailsUnderDefaultPolicy()
    {
        Profile profile = BuildProfile(memoryMiB: 524288); // 512 GiB, above default 256 GiB
        ProfileLoader loader = new();

        ApiResponse<Profile> result = loader.Validate(profile);

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "profile.resources.memoryMiB.range");
    }

    [TestMethod]
    public void Memory_AboveDefaultCeiling_PassesWhenPolicyWidensIt()
    {
        Profile profile = BuildProfile(memoryMiB: 524288);
        ResearchSettings settings = ResearchSettings.Default with
        {
            Limits = LimitPolicy.Default with { MemoryMiBMax = 524288 }, // widened to 512 GiB
        };
        ProfileLoader loader = new();

        ApiResponse<Profile> result = loader.Validate(profile, settings);

        Assert.IsTrue(result.Success, result.Error);
    }

    [TestMethod]
    public void Vcpu_BelowFloor_FailsEvenWhenPolicyTightensIt()
    {
        Profile profile = BuildProfile(vcpu: 1);
        ResearchSettings settings = ResearchSettings.Default with
        {
            Limits = LimitPolicy.Default with { VcpuMin = 2 }, // tighten the floor
        };
        ProfileLoader loader = new();

        ApiResponse<Profile> result = loader.Validate(profile, settings);

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "profile.resources.vcpu.range");
    }

    [TestMethod]
    public void RetentionDays_AboveDefault_PassesUnderWidenedPolicy()
    {
        Profile profile = BuildProfile(retentionDays: 36500); // 100 years
        ResearchSettings settings = ResearchSettings.Default with
        {
            Limits = LimitPolicy.Default with { RetentionDaysMax = 36500 },
        };
        ProfileLoader loader = new();

        ApiResponse<Profile> result = loader.Validate(profile, settings);

        Assert.IsTrue(result.Success, result.Error);
    }

    private static Profile BuildProfile(int vcpu = 2, int memoryMiB = 4096, int diskGiB = 40, int retentionDays = 30)
    {
        return new Profile
        {
            SchemaVersion = "0.1.0",
            Id = "limit-policy-fixture",
            Revision = 1,
            Name = "Limit Policy Fixture",
            OsFamily = "windows",
            Isolation = new ProfileIsolation { Mode = "offline", ScopeRequired = false },
            BaseImage = new ProfileBaseImage
            {
                Id = "img-x",
                Version = "1.0.0",
                Sha256 = new string('0', 64),
            },
            Resources = new ProfileResources { Vcpu = vcpu, MemoryMiB = memoryMiB, DiskGiB = diskGiB },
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
            Steps = [new ProfileStep { Id = "s1", Type = "preflight" }],
            Evidence = new ProfileEvidence { RetentionDays = retentionDays },
        };
    }
}
