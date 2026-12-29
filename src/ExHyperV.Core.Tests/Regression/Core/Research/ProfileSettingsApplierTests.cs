using System.Collections.Generic;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// T13b-3 tighten-only invariant on <see cref="ProfileSettings"/>. A profile
/// overlay may only make rules stricter than the global settings; any
/// loosening attempt fails hard.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ProfileSettingsApplierTests
{
    [TestMethod]
    public void Apply_NullOverlay_ReturnsGlobalUnchanged()
    {
        ResearchSettings global = ResearchSettings.Default;

        ApiResponse<ResearchSettings> result = ProfileSettingsApplier.ApplyTightenOnly(null, global);

        Assert.IsTrue(result.Success);
        Assert.AreSame(global, result.Data);
    }

    // ────────────────────────────────────────────────────────────
    // Safety: reserved — refused when non-empty
    // ────────────────────────────────────────────────────────────

    [TestMethod]
    public void Apply_SafetyOverrides_NotSupported_InV0_1()
    {
        ProfileSettings overlay = new(
            Safety: new ProfileSafetyOverlay(new Dictionary<string, ValidationSeverity>
            {
                ["profile.resources.memory.tight"] = ValidationSeverity.Error,
            }));

        ApiResponse<ResearchSettings> result = ProfileSettingsApplier.ApplyTightenOnly(overlay, ResearchSettings.Default);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.Unsupported, result.ErrorKind);
        StringAssert.StartsWith(result.Error!, "profile.settings.safety.notSupported");
    }

    [TestMethod]
    public void Apply_SafetyEmpty_Allowed()
    {
        ProfileSettings overlay = new(Safety: new ProfileSafetyOverlay(Overrides: null));

        ApiResponse<ResearchSettings> result = ProfileSettingsApplier.ApplyTightenOnly(overlay, ResearchSettings.Default);

        Assert.IsTrue(result.Success, result.Error);
    }

    // ────────────────────────────────────────────────────────────
    // Limits: narrow-only
    // ────────────────────────────────────────────────────────────

    [TestMethod]
    public void Apply_LimitsNarrower_Allowed()
    {
        // Global VcpuMax=64. Profile proposes 8 — lowering a max is tightening.
        ProfileSettings overlay = new(Limits: new ProfileLimitOverlay(VcpuMax: 8, MemoryMiBMin: 2048));

        ApiResponse<ResearchSettings> result = ProfileSettingsApplier.ApplyTightenOnly(overlay, ResearchSettings.Default);

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(8, result.Data!.Limits.VcpuMax);
        Assert.AreEqual(2048, result.Data.Limits.MemoryMiBMin);
    }

    [TestMethod]
    public void Apply_LimitsRaiseMax_LoosenRefused_NamingField()
    {
        // Global VcpuMax=64. Profile proposes 128 — raising max is loosening.
        ProfileSettings overlay = new(Limits: new ProfileLimitOverlay(VcpuMax: 128));

        ApiResponse<ResearchSettings> result = ProfileSettingsApplier.ApplyTightenOnly(overlay, ResearchSettings.Default);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.InvalidArgument, result.ErrorKind);
        StringAssert.StartsWith(result.Error!, "profile.settings.limits.vcpuMax.loosenRefused");
        StringAssert.Contains(result.Error!, "128");
        StringAssert.Contains(result.Error!, "64");
    }

    [TestMethod]
    public void Apply_LimitsLowerMin_LoosenRefused()
    {
        // Global VcpuMin=1. Profile proposes 0 would be caught by the loader,
        // but here we test proposing a value BELOW global min. Global min=1,
        // propose 0 → would mean the profile allows vcpu=0, which global
        // forbids. That's loosening the floor.
        ProfileSettings overlay = new(Limits: new ProfileLimitOverlay(VcpuMin: 0));

        ApiResponse<ResearchSettings> result = ProfileSettingsApplier.ApplyTightenOnly(overlay, ResearchSettings.Default);

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "profile.settings.limits.vcpuMin.loosenRefused");
    }

    [TestMethod]
    public void Apply_LimitsRaiseMin_Allowed()
    {
        // Global VcpuMin=1. Profile proposes 4 — raising the floor is tightening.
        ProfileSettings overlay = new(Limits: new ProfileLimitOverlay(VcpuMin: 4));

        ApiResponse<ResearchSettings> result = ProfileSettingsApplier.ApplyTightenOnly(overlay, ResearchSettings.Default);

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(4, result.Data!.Limits.VcpuMin);
    }

    [TestMethod]
    public void Apply_LimitsExtendsChainMaxDepth_LowerIsTighten()
    {
        // Global ExtendsChainMaxDepth=8. Profile proposes 4 — shorter chain, tightening.
        ProfileSettings overlay = new(Limits: new ProfileLimitOverlay(ExtendsChainMaxDepth: 4));

        ApiResponse<ResearchSettings> result = ProfileSettingsApplier.ApplyTightenOnly(overlay, ResearchSettings.Default);

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(4, result.Data!.Limits.ExtendsChainMaxDepth);
    }

    // ────────────────────────────────────────────────────────────
    // Allowed: subset-only
    // ────────────────────────────────────────────────────────────

    [TestMethod]
    public void Apply_AllowedSubset_Allowed()
    {
        // Global osFamily=[windows, linux, any]. Profile narrows to [windows].
        ProfileSettings overlay = new(Allowed: new ProfileAllowedOverlay(new Dictionary<string, IReadOnlyList<string>>
        {
            ["osFamily"] = ["windows"],
        }));

        ApiResponse<ResearchSettings> result = ProfileSettingsApplier.ApplyTightenOnly(overlay, ResearchSettings.Default);

        Assert.IsTrue(result.Success, result.Error);
        CollectionAssert.AreEqual(new[] { "windows" }, (System.Collections.ICollection)result.Data!.Enums.OsFamily);
    }

    [TestMethod]
    public void Apply_AllowedAddsNewValue_LoosenRefused_NamingValue()
    {
        // Global osFamily=[windows, linux, any]. Profile adds "freebsd" — that's
        // a value global doesn't allow, so the profile is loosening.
        ProfileSettings overlay = new(Allowed: new ProfileAllowedOverlay(new Dictionary<string, IReadOnlyList<string>>
        {
            ["osFamily"] = ["windows", "linux", "any", "freebsd"],
        }));

        ApiResponse<ResearchSettings> result = ProfileSettingsApplier.ApplyTightenOnly(overlay, ResearchSettings.Default);

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "profile.settings.allowed.osFamily.loosenRefused");
        StringAssert.Contains(result.Error!, "freebsd");
    }

    [TestMethod]
    public void Apply_AllowedUnknownEnum_FailsHard()
    {
        ProfileSettings overlay = new(Allowed: new ProfileAllowedOverlay(new Dictionary<string, IReadOnlyList<string>>
        {
            ["osFaimly"] = ["windows"],
        }));

        ApiResponse<ResearchSettings> result = ProfileSettingsApplier.ApplyTightenOnly(overlay, ResearchSettings.Default);

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "profile.settings.allowed.osFaimly.unknown");
    }

    [TestMethod]
    public void Apply_LimitsAndAllowed_ComposeCleanly()
    {
        ProfileSettings overlay = new(
            Limits: new ProfileLimitOverlay(VcpuMax: 16),
            Allowed: new ProfileAllowedOverlay(new Dictionary<string, IReadOnlyList<string>>
            {
                ["osFamily"] = ["windows", "linux"],
            }));

        ApiResponse<ResearchSettings> result = ProfileSettingsApplier.ApplyTightenOnly(overlay, ResearchSettings.Default);

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(16, result.Data!.Limits.VcpuMax);
        Assert.AreEqual(2, result.Data.Enums.OsFamily.Count);
    }
}
