using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// User-facing read/write/reset over the settings overlay files. Every write
/// is validated through the loader before landing; a change that would not
/// load is refused.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ResearchSettingsServiceTests
{
    private string overlayRoot = string.Empty;
    private ResearchSettings defaults = ResearchSettings.Default;

    [TestInitialize]
    public void CreateIsolatedOverlayRoot()
    {
        overlayRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-SettingsServiceTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(overlayRoot);
        defaults = ResearchSettings.Default with
        {
            Paths = PathConfig.Default with
            {
                OverlaySafetyPolicy = Path.Combine(overlayRoot, "safety-policy.json"),
                OverlayLimitPolicy = Path.Combine(overlayRoot, "limit-policy.json"),
                OverlayAllowedValues = Path.Combine(overlayRoot, "allowed-values.json"),
            },
        };
    }

    [TestCleanup]
    public void RemoveIsolatedOverlayRoot()
    {
        try { Directory.Delete(overlayRoot, recursive: true); } catch { /* best-effort */ }
    }

    [TestMethod]
    public async Task Load_WithNoOverlays_ReturnsDefaults()
    {
        ResearchSettingsService service = new(defaults);

        SettingsLoadResult result = (await service.LoadAsync()).Data!;

        Assert.AreEqual(0, result.Settings.Safety.Overrides.Count);
        Assert.IsTrue(result.Files.All(f => f.State == SettingsFileState.Absent));
    }

    [TestMethod]
    public async Task SetSafetyOverride_WritesFile_AndLoaderPicksItUp()
    {
        ResearchSettingsService service = new(defaults);

        SettingsLoadResult result = (await service.SetSafetyOverrideAsync("profile.resources.memory.tight", ValidationSeverity.Preference)).Data!;

        Assert.AreEqual(ValidationSeverity.Preference,
            result.Settings.Safety.Overrides["profile.resources.memory.tight"]);
        Assert.IsTrue(File.Exists(defaults.Paths.OverlaySafetyPolicy));
    }

    [TestMethod]
    public async Task SetSafetyOverride_InvariantCode_IsRefused()
    {
        ResearchSettingsService service = new(defaults);

        ApiResponse<SettingsLoadResult> result = await service.SetSafetyOverrideAsync("profile.id.required", ValidationSeverity.Warning);

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "settings.safety.overrides.invariant");
        Assert.IsFalse(File.Exists(defaults.Paths.OverlaySafetyPolicy),
            "An invariant-override attempt must not leave a file behind.");
    }

    [TestMethod]
    public async Task SetSafetyOverride_Twice_SecondReplacesFirst()
    {
        ResearchSettingsService service = new(defaults);

        await service.SetSafetyOverrideAsync("some.code", ValidationSeverity.Warning);
        SettingsLoadResult result = (await service.SetSafetyOverrideAsync("some.code", ValidationSeverity.Preference)).Data!;

        Assert.AreEqual(1, result.Settings.Safety.Overrides.Count);
        Assert.AreEqual(ValidationSeverity.Preference, result.Settings.Safety.Overrides["some.code"]);
    }

    [TestMethod]
    public async Task RemoveSafetyOverride_AbsentKey_IsIdempotent()
    {
        ResearchSettingsService service = new(defaults);

        ApiResponse<SettingsLoadResult> result = await service.RemoveSafetyOverrideAsync("unknown.code");

        Assert.IsTrue(result.Success, result.Error);
    }

    [TestMethod]
    public async Task RemoveSafetyOverride_PresentKey_RemovesIt()
    {
        ResearchSettingsService service = new(defaults);
        await service.SetSafetyOverrideAsync("some.code", ValidationSeverity.Warning);
        await service.SetSafetyOverrideAsync("other.code", ValidationSeverity.Preference);

        SettingsLoadResult result = (await service.RemoveSafetyOverrideAsync("some.code")).Data!;

        Assert.AreEqual(1, result.Settings.Safety.Overrides.Count);
        Assert.IsTrue(result.Settings.Safety.Overrides.ContainsKey("other.code"));
    }

    [TestMethod]
    public async Task SetAllowedValues_Subset_Allowed()
    {
        ResearchSettingsService service = new(defaults);

        SettingsLoadResult result = (await service.SetAllowedValuesAsync(
            "osFamily", ["windows", "linux", "any", "freebsd"])).Data!;

        Assert.IsTrue(result.Settings.Enums.AllowsOsFamily("freebsd"));
    }

    [TestMethod]
    public async Task SetAllowedValues_RemovesBuiltInRequired_Refused_FileUnchanged()
    {
        ResearchSettingsService service = new(defaults);

        ApiResponse<SettingsLoadResult> result = await service.SetAllowedValuesAsync("osFamily", ["linux", "any"]);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error!, "settings.write.validationFailed");
        StringAssert.Contains(result.Error!, "builtInDependency");
        // A refused write must leave no file behind — the loader would otherwise
        // see a broken state on the next read.
        Assert.IsFalse(File.Exists(defaults.Paths.OverlayAllowedValues),
            "A write that fails validation must not land a file.");
    }

    [TestMethod]
    public async Task SetAllowedValues_RefusedWrite_PreservesPreviousGoodState()
    {
        ResearchSettingsService service = new(defaults);
        // Land a good state first.
        await service.SetAllowedValuesAsync("osFamily", ["windows", "linux", "any", "freebsd"]);
        Assert.IsTrue(File.Exists(defaults.Paths.OverlayAllowedValues));

        // Now attempt a write that would fail — must NOT clobber the good state.
        ApiResponse<SettingsLoadResult> refused = await service.SetAllowedValuesAsync("osFamily", ["linux", "any"]);

        Assert.IsFalse(refused.Success);
        SettingsLoadResult reload = (await service.LoadAsync()).Data!;
        Assert.IsTrue(reload.Settings.Enums.AllowsOsFamily("freebsd"),
            "Refused write must leave the previous good state in place.");
    }

    [TestMethod]
    public async Task Reset_DeletesAllOverlayFiles_ReturnsWhatWasDeleted()
    {
        ResearchSettingsService service = new(defaults);
        await service.SetSafetyOverrideAsync("code.a", ValidationSeverity.Warning);
        await service.SetAllowedValuesAsync("osFamily", ["windows", "linux", "any", "freebsd"]);

        SettingsResetResult result = (await service.ResetAsync()).Data!;

        Assert.AreEqual(2, result.Deleted.Count);
        Assert.IsTrue(result.Deleted.Any(p => p == defaults.Paths.OverlaySafetyPolicy));
        Assert.IsTrue(result.Deleted.Any(p => p == defaults.Paths.OverlayAllowedValues));
        Assert.IsTrue(result.AlreadyAbsent.Any(p => p == defaults.Paths.OverlayLimitPolicy));
        Assert.IsFalse(File.Exists(defaults.Paths.OverlaySafetyPolicy));
        Assert.IsFalse(File.Exists(defaults.Paths.OverlayAllowedValues));
    }

    [TestMethod]
    public async Task Reset_OnNoFiles_AllAbsent_SucceedsNoop()
    {
        ResearchSettingsService service = new(defaults);

        SettingsResetResult result = (await service.ResetAsync()).Data!;

        Assert.AreEqual(0, result.Deleted.Count);
        Assert.AreEqual(3, result.AlreadyAbsent.Count);
    }

    [TestMethod]
    public async Task EndToEnd_SetSetReset_ReturnsToDefaults()
    {
        ResearchSettingsService service = new(defaults);
        await service.SetSafetyOverrideAsync("code.a", ValidationSeverity.Warning);
        await service.SetSafetyOverrideAsync("code.b", ValidationSeverity.Preference);
        SettingsLoadResult after = (await service.LoadAsync()).Data!;
        Assert.AreEqual(2, after.Settings.Safety.Overrides.Count);

        await service.ResetAsync();
        SettingsLoadResult reset = (await service.LoadAsync()).Data!;

        Assert.AreEqual(0, reset.Settings.Safety.Overrides.Count);
        Assert.IsTrue(reset.Files.All(f => f.State == SettingsFileState.Absent));
    }
}
