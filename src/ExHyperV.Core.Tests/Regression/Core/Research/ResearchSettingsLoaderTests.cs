using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// File-based safety-policy loading. A missing file is normal; a malformed
/// file is a hard failure; an invariant override attempt is refused; unknown
/// severity values become non-fatal issues.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ResearchSettingsLoaderTests
{
    private string overlayRoot = string.Empty;
    private ResearchSettings defaults = ResearchSettings.Default;

    [TestInitialize]
    public void CreateIsolatedOverlayRoot()
    {
        overlayRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-SettingsTests", Guid.NewGuid().ToString("N"));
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
    public async Task Load_NoFile_ReturnsDefaultsAndAbsentStatus()
    {
        ResearchSettingsLoader loader = new(defaults);

        SettingsLoadResult result = (await loader.LoadAsync()).Data!;

        Assert.AreEqual(0, result.Settings.Safety.Overrides.Count);
        Assert.AreEqual(LimitPolicy.Default, result.Settings.Limits);
        Assert.AreEqual(AllowedValues.Default, result.Settings.Enums);
        Assert.AreEqual(3, result.Files.Count);
        Assert.IsTrue(result.Files.All(f => f.State == SettingsFileState.Absent));
        Assert.AreEqual(0, result.Issues.Count);
    }

    [TestMethod]
    public async Task Load_ValidOverrides_AppliesThem()
    {
        File.WriteAllText(defaults.Paths.OverlaySafetyPolicy, """
            {
              "schemaVersion": "0.1.0",
              "overrides": {
                "profile.resources.memory.tight": "Preference",
                "probe.checkpoints.unavailable": "Warning"
              }
            }
            """);
        ResearchSettingsLoader loader = new(defaults);

        SettingsLoadResult result = (await loader.LoadAsync()).Data!;

        Assert.AreEqual(2, result.Settings.Safety.Overrides.Count);
        Assert.AreEqual(ValidationSeverity.Preference, result.Settings.Safety.Overrides["profile.resources.memory.tight"]);
        Assert.AreEqual(ValidationSeverity.Warning, result.Settings.Safety.Overrides["probe.checkpoints.unavailable"]);
        Assert.AreEqual(SettingsFileState.Applied,
            result.Files.Single(f => f.Path == defaults.Paths.OverlaySafetyPolicy).State);
    }

    [TestMethod]
    public async Task Load_InvariantOverride_FailsHard_NoSilentFallback()
    {
        // profile.id.required is invariant — the loader must refuse rather than
        // skip the entry and silently keep the default behaviour.
        File.WriteAllText(defaults.Paths.OverlaySafetyPolicy, """
            { "schemaVersion": "0.1.0", "overrides": { "profile.id.required": "Warning" } }
            """);
        ResearchSettingsLoader loader = new(defaults);

        ApiResponse<SettingsLoadResult> result = await loader.LoadAsync();

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.InvalidArgument, result.ErrorKind);
        StringAssert.StartsWith(result.Error!, "settings.safety.overrides.invariant");
        StringAssert.Contains(result.Error!, "profile.id.required");
    }

    [TestMethod]
    public async Task Load_MalformedJson_FailsHard()
    {
        File.WriteAllText(defaults.Paths.OverlaySafetyPolicy, "{ this is not valid json");
        ResearchSettingsLoader loader = new(defaults);

        ApiResponse<SettingsLoadResult> result = await loader.LoadAsync();

        Assert.IsFalse(result.Success, "A malformed file must not silently fall back to defaults.");
        StringAssert.StartsWith(result.Error!, "settings.safety.parse.failed");
    }

    [TestMethod]
    public async Task Load_UnsupportedSchemaVersion_FailsHard()
    {
        File.WriteAllText(defaults.Paths.OverlaySafetyPolicy, """
            { "schemaVersion": "9.9.9", "overrides": {} }
            """);
        ResearchSettingsLoader loader = new(defaults);

        ApiResponse<SettingsLoadResult> result = await loader.LoadAsync();

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.Unsupported, result.ErrorKind);
        StringAssert.StartsWith(result.Error!, "settings.safety.schemaVersion.unsupported");
    }

    [TestMethod]
    public async Task Load_MissingSchemaVersion_AcceptedForPreRelease()
    {
        // Pre-release manifests may omit schemaVersion; when v0.1 ships, this
        // relaxes to a hard requirement. Pinned here so the behaviour change
        // breaks a test rather than drifting.
        File.WriteAllText(defaults.Paths.OverlaySafetyPolicy, """
            { "overrides": { "profile.resources.vcpu.range": "Warning" } }
            """);
        ResearchSettingsLoader loader = new(defaults);

        SettingsLoadResult result = (await loader.LoadAsync()).Data!;

        Assert.AreEqual(ValidationSeverity.Warning, result.Settings.Safety.Overrides["profile.resources.vcpu.range"]);
    }

    [TestMethod]
    public async Task Load_UnknownSeverityString_LogsIssue_SkipsOverride_StaysAppliedWithIssues()
    {
        File.WriteAllText(defaults.Paths.OverlaySafetyPolicy, """
            {
              "schemaVersion": "0.1.0",
              "overrides": {
                "profile.resources.memory.tight": "VeryBad",
                "profile.resources.vcpu.range": "Warning"
              }
            }
            """);
        ResearchSettingsLoader loader = new(defaults);

        SettingsLoadResult result = (await loader.LoadAsync()).Data!;

        Assert.IsFalse(result.Settings.Safety.Overrides.ContainsKey("profile.resources.memory.tight"),
            "Unknown severity must result in the override being skipped.");
        Assert.AreEqual(ValidationSeverity.Warning, result.Settings.Safety.Overrides["profile.resources.vcpu.range"]);

        SettingsValidationIssue issue = result.Issues.Single();
        StringAssert.Contains(issue.Message, "VeryBad");
        Assert.AreEqual("/overrides/profile.resources.memory.tight", issue.Pointer);
        Assert.AreEqual(SettingsFileState.AppliedWithIssues,
            result.Files.Single(f => f.Path == defaults.Paths.OverlaySafetyPolicy).State);
    }

    [TestMethod]
    public async Task Load_EmptyOverridesObject_AppliesCleanly()
    {
        File.WriteAllText(defaults.Paths.OverlaySafetyPolicy, """
            { "schemaVersion": "0.1.0", "overrides": {} }
            """);
        ResearchSettingsLoader loader = new(defaults);

        SettingsLoadResult result = (await loader.LoadAsync()).Data!;

        Assert.AreEqual(0, result.Settings.Safety.Overrides.Count);
        Assert.AreEqual(SettingsFileState.Applied,
            result.Files.Single(f => f.Path == defaults.Paths.OverlaySafetyPolicy).State);
    }

    // ────────────────────────────────────────────────────────────
    // T13b-2a: LimitPolicy overlay
    // ────────────────────────────────────────────────────────────

    [TestMethod]
    public async Task Load_LimitsMergePartialWithDefaults()
    {
        File.WriteAllText(defaults.Paths.OverlayLimitPolicy, """
            { "schemaVersion": "0.1.0", "vcpuMax": 32, "memoryMiBMin": 1024 }
            """);
        ResearchSettingsLoader loader = new(defaults);

        LimitPolicy limits = (await loader.LoadAsync()).Data!.Settings.Limits;

        Assert.AreEqual(32, limits.VcpuMax, "Explicit override must apply.");
        Assert.AreEqual(1, limits.VcpuMin, "Unspecified field must keep the default.");
        Assert.AreEqual(1024, limits.MemoryMiBMin);
        Assert.AreEqual(262144, limits.MemoryMiBMax);
    }

    [TestMethod]
    public async Task Load_LimitsNonPositive_FailsHard()
    {
        File.WriteAllText(defaults.Paths.OverlayLimitPolicy, """
            { "schemaVersion": "0.1.0", "vcpuMin": 0 }
            """);
        ResearchSettingsLoader loader = new(defaults);

        ApiResponse<SettingsLoadResult> result = await loader.LoadAsync();

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "settings.limits.vcpuMin.nonPositive");
    }

    [TestMethod]
    public async Task Load_LimitsMaxBelowMin_FailsHard()
    {
        File.WriteAllText(defaults.Paths.OverlayLimitPolicy, """
            { "schemaVersion": "0.1.0", "vcpuMin": 8, "vcpuMax": 4 }
            """);
        ResearchSettingsLoader loader = new(defaults);

        ApiResponse<SettingsLoadResult> result = await loader.LoadAsync();

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "settings.limits.vcpu.maxBelowMin");
    }

    [TestMethod]
    public async Task Load_LimitsMalformedJson_FailsHard()
    {
        File.WriteAllText(defaults.Paths.OverlayLimitPolicy, "{ oops");
        ResearchSettingsLoader loader = new(defaults);

        ApiResponse<SettingsLoadResult> result = await loader.LoadAsync();

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "settings.limits.parse.failed");
    }

    [TestMethod]
    public async Task Load_LimitsUnsupportedSchemaVersion_FailsHard()
    {
        File.WriteAllText(defaults.Paths.OverlayLimitPolicy, """
            { "schemaVersion": "9.9.9" }
            """);
        ResearchSettingsLoader loader = new(defaults);

        ApiResponse<SettingsLoadResult> result = await loader.LoadAsync();

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "settings.limits.schemaVersion.unsupported");
    }

    [TestMethod]
    public async Task Load_LimitsMissingSchemaVersion_AcceptedForPreRelease()
    {
        File.WriteAllText(defaults.Paths.OverlayLimitPolicy, """
            { "vcpuMax": 16 }
            """);
        ResearchSettingsLoader loader = new(defaults);

        LimitPolicy limits = (await loader.LoadAsync()).Data!.Settings.Limits;

        Assert.AreEqual(16, limits.VcpuMax);
    }

    // ────────────────────────────────────────────────────────────
    // T13b-2a: AllowedValues overlay
    // ────────────────────────────────────────────────────────────

    [TestMethod]
    public async Task Load_AllowedValues_AdditiveReplace_AppliesWhenNoBuiltInLoss()
    {
        // Adding "freebsd" to osFamily and keeping windows/linux/any — no removal.
        File.WriteAllText(defaults.Paths.OverlayAllowedValues, """
            {
              "schemaVersion": "0.1.0",
              "allowed": { "osFamily": ["windows", "linux", "any", "freebsd"] }
            }
            """);
        ResearchSettingsLoader loader = new(defaults);

        AllowedValues enums = (await loader.LoadAsync()).Data!.Settings.Enums;

        Assert.IsTrue(enums.AllowsOsFamily("freebsd"));
        Assert.IsTrue(enums.AllowsOsFamily("windows"));
    }

    [TestMethod]
    public async Task Load_AllowedValues_RemovesShippedValueRequiredByBuiltIn_FailsHard_NamingProfile()
    {
        // Removing "windows" from osFamily — the "refuse" decision from T13b-2a:
        // name the built-in profile that would break.
        File.WriteAllText(defaults.Paths.OverlayAllowedValues, """
            {
              "schemaVersion": "0.1.0",
              "allowed": { "osFamily": ["linux", "any"] }
            }
            """);
        ResearchSettingsLoader loader = new(defaults);

        ApiResponse<SettingsLoadResult> result = await loader.LoadAsync();

        Assert.IsFalse(result.Success, "Removing a built-in's dependency must be refused, not silent.");
        StringAssert.StartsWith(result.Error!, "settings.allowedValues.builtInDependency");
        StringAssert.Contains(result.Error!, "windows-binary-triage");
        StringAssert.Contains(result.Error!, "'windows'");
    }

    [TestMethod]
    public async Task Load_AllowedValues_RemovesNetworkedModeRequiredByNetworkedBuiltIn_FailsHard()
    {
        // Networked built-in needs "networked" in isolationMode.
        File.WriteAllText(defaults.Paths.OverlayAllowedValues, """
            {
              "schemaVersion": "0.1.0",
              "allowed": { "isolationMode": ["offline", "private"] }
            }
            """);
        ResearchSettingsLoader loader = new(defaults);

        ApiResponse<SettingsLoadResult> result = await loader.LoadAsync();

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error!, "windows-binary-triage-networked");
    }

    [TestMethod]
    public async Task Load_AllowedValues_EmptyList_FailsHard()
    {
        File.WriteAllText(defaults.Paths.OverlayAllowedValues, """
            {
              "schemaVersion": "0.1.0",
              "allowed": { "stepType": [] }
            }
            """);
        ResearchSettingsLoader loader = new(defaults);

        ApiResponse<SettingsLoadResult> result = await loader.LoadAsync();

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "settings.allowedValues.stepType.empty");
    }

    [TestMethod]
    public async Task Load_AllowedValues_UnknownEnumKey_LogsIssue_StaysAppliedWithIssues()
    {
        // "osFaimly" is a typo — logged and skipped, not fatal, so the file
        // still applies for correctly-named keys.
        File.WriteAllText(defaults.Paths.OverlayAllowedValues, """
            {
              "schemaVersion": "0.1.0",
              "allowed": {
                "osFaimly": ["windows", "linux", "any"],
                "stepType": ["preflight", "provision", "run", "collect", "sanitize", "reset", "manual", "replay"]
              }
            }
            """);
        ResearchSettingsLoader loader = new(defaults);

        SettingsLoadResult result = (await loader.LoadAsync()).Data!;

        SettingsValidationIssue issue = result.Issues.Single();
        StringAssert.Contains(issue.Message, "osFaimly");
        Assert.AreEqual("/allowed/osFaimly", issue.Pointer);
        Assert.IsTrue(result.Settings.Enums.AllowsStepType("replay"), "Correctly-named override must still apply.");
        Assert.AreEqual(SettingsFileState.AppliedWithIssues,
            result.Files.Single(f => f.Path == defaults.Paths.OverlayAllowedValues).State);
    }

    [TestMethod]
    public async Task Load_AllowedValues_MalformedJson_FailsHard()
    {
        File.WriteAllText(defaults.Paths.OverlayAllowedValues, "not even close to json");
        ResearchSettingsLoader loader = new(defaults);

        ApiResponse<SettingsLoadResult> result = await loader.LoadAsync();

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "settings.allowedValues.parse.failed");
    }

    [TestMethod]
    public async Task Load_AllowedValues_MissingSchemaVersion_AcceptedForPreRelease()
    {
        File.WriteAllText(defaults.Paths.OverlayAllowedValues, """
            { "allowed": { "toolSide": ["host", "guest", "manual", "orchestrator"] } }
            """);
        ResearchSettingsLoader loader = new(defaults);

        AllowedValues enums = (await loader.LoadAsync()).Data!.Settings.Enums;

        Assert.IsTrue(enums.AllowsToolSide("orchestrator"));
    }

    // ────────────────────────────────────────────────────────────
    // Multi-file integration
    // ────────────────────────────────────────────────────────────

    [TestMethod]
    public async Task Load_AllThreeFilesApplied_StatusReportsEachSeparately()
    {
        File.WriteAllText(defaults.Paths.OverlaySafetyPolicy, """
            { "schemaVersion": "0.1.0", "overrides": {} }
            """);
        File.WriteAllText(defaults.Paths.OverlayLimitPolicy, """
            { "schemaVersion": "0.1.0", "vcpuMax": 16 }
            """);
        File.WriteAllText(defaults.Paths.OverlayAllowedValues, """
            { "schemaVersion": "0.1.0", "allowed": {} }
            """);
        ResearchSettingsLoader loader = new(defaults);

        SettingsLoadResult result = (await loader.LoadAsync()).Data!;

        Assert.AreEqual(3, result.Files.Count);
        Assert.IsTrue(result.Files.All(f => f.State == SettingsFileState.Applied));
    }

    [TestMethod]
    public async Task SettingsAreAuthoritativeAtPlanTime_NotStartTime()
    {
        // This test pins the design contract from T13b-2's design note:
        // the loaded policy drives validation at plan time; a settings file
        // edited AFTER PlanAsync does not retroactively change the Run's
        // Findings snapshot.
        File.WriteAllText(defaults.Paths.OverlaySafetyPolicy, """
            { "schemaVersion": "0.1.0", "overrides": {} }
            """);
        ResearchSettingsLoader loader = new(defaults);
        ResearchSettings pinnedAtPlanTime = (await loader.LoadAsync()).Data!.Settings;

        // Mutate the file after the "plan-time" load.
        File.WriteAllText(defaults.Paths.OverlaySafetyPolicy, """
            {
              "schemaVersion": "0.1.0",
              "overrides": { "profile.resources.vcpu.range": "Preference" }
            }
            """);

        // The previously-loaded settings must not reflect the edit — they are a
        // snapshot. A fresh load sees the change, which is the caller's choice.
        Assert.AreEqual(0, pinnedAtPlanTime.Safety.Overrides.Count,
            "Loaded settings are a snapshot and must not mutate when the overlay file changes.");

        ResearchSettings reloaded = (await loader.LoadAsync()).Data!.Settings;
        Assert.AreEqual(1, reloaded.Safety.Overrides.Count,
            "A fresh load must see the updated file.");
    }
}
