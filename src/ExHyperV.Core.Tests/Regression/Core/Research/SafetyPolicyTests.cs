using System.Collections.Generic;
using System.Linq;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// SafetyPolicy is the "which rules block vs warn" toggle. Tests cover
/// downgrade, upgrade, invariant protection, and the finding-level API.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class SafetyPolicyTests
{
    [TestMethod]
    public void Downgrade_OfflineClipboardGate_LetsProfileValidate()
    {
        Profile profile = BuildOfflineProfile(integrationOverride: integration => integration with { Clipboard = true });
        SafetyPolicy policy = new(new Dictionary<string, ValidationSeverity>
        {
            ["profile.integration.clipboard.offlineConst"] = ValidationSeverity.Warning,
        });
        ResearchSettings settings = ResearchSettings.Default with { Safety = policy };
        ProfileLoader loader = new();

        ApiResponse<Profile> result = loader.Validate(profile, settings);

        Assert.IsTrue(result.Success,
            "Downgrading the clipboard gate to Warning must unblock the profile.");

        IReadOnlyList<ProfileValidationFinding> findings = loader.ValidateAll(profile, settings);
        ProfileValidationFinding? clipboardFinding = findings
            .FirstOrDefault(f => f.Code == "profile.integration.clipboard.offlineConst");
        Assert.IsNotNull(clipboardFinding, "The rule still emits a finding — it was downgraded, not silenced.");
        Assert.AreEqual(ValidationSeverity.Warning, clipboardFinding.Severity);
    }

    [TestMethod]
    public void Skip_OfflineClipboardGate_RemovesFindingEntirely()
    {
        Profile profile = BuildOfflineProfile(integrationOverride: integration => integration with { Clipboard = true });
        SafetyPolicy policy = new(new Dictionary<string, ValidationSeverity>
        {
            ["profile.integration.clipboard.offlineConst"] = ValidationSeverity.Skipped,
        });
        ResearchSettings settings = ResearchSettings.Default with { Safety = policy };
        ProfileLoader loader = new();

        ApiResponse<Profile> blocking = loader.Validate(profile, settings);
        IReadOnlyList<ProfileValidationFinding> findings = loader.ValidateAll(profile, settings);

        Assert.IsTrue(blocking.Success);
        Assert.IsFalse(findings.Any(f => f.Code == "profile.integration.clipboard.offlineConst"),
            "Skipped severity drops the finding entirely — nothing to render in the UI.");
    }

    [TestMethod]
    public void Upgrade_PreferenceToError_BlocksLoad()
    {
        // revision=0 defaults to Error anyway. Use schemaVersion
        // migration if available... actually simplest: start with declared=Preference
        // in a synthetic rule. Since all existing rules declare Error, we can't
        // test upgrade through the validator directly without adding a new rule.
        // Verify the GetSeverity contract instead.
        SafetyPolicy policy = new(new Dictionary<string, ValidationSeverity>
        {
            ["some.future.preferenceRule"] = ValidationSeverity.Error,
        });

        ValidationSeverity resolved = policy.GetSeverity("some.future.preferenceRule", ValidationSeverity.Preference);

        Assert.AreEqual(ValidationSeverity.Error, resolved,
            "Policy can upgrade too — a researcher who always wants to see X blocking says so.");
    }

    [TestMethod]
    public void Invariant_SentinelRule_CannotBeDowngraded_ViaLoader()
    {
        // Build a profile with the REPLACE_ME sentinel sha256. Even with a
        // permissive policy, load must fail.
        Profile profile = BuildOfflineProfile(baseImageOverride: img => img with { Sha256 = "REPLACE_ME" });
        SafetyPolicy policy = new(new Dictionary<string, ValidationSeverity>
        {
            ["profile.baseImage.sha256.pattern"] = ValidationSeverity.Skipped,
        });
        ResearchSettings settings = ResearchSettings.Default with { Safety = policy };
        ProfileLoader loader = new();

        ApiResponse<Profile> result = loader.Validate(profile, settings);

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "profile.baseImage.sha256.pattern",
            "The sentinel gate is an invariant — no policy weakens it.");
    }

    [TestMethod]
    public void NoOverride_UsesDeclaredSeverity()
    {
        SafetyPolicy policy = SafetyPolicy.Default;

        Assert.AreEqual(ValidationSeverity.Error, policy.GetSeverity("anything", ValidationSeverity.Error));
        Assert.AreEqual(ValidationSeverity.Warning, policy.GetSeverity("anything", ValidationSeverity.Warning));
        Assert.AreEqual(ValidationSeverity.Preference, policy.GetSeverity("anything", ValidationSeverity.Preference));
    }

    private static Profile BuildOfflineProfile(
        System.Func<ProfileIntegration, ProfileIntegration>? integrationOverride = null,
        System.Func<ProfileBaseImage, ProfileBaseImage>? baseImageOverride = null)
    {
        ProfileIntegration integration = new()
        {
            Clipboard = false,
            Usb = false,
            HostMounts = [],
            Passthrough = [],
            EnhancedSession = false,
        };
        if (integrationOverride is not null) integration = integrationOverride(integration);

        ProfileBaseImage baseImage = new()
        {
            Id = "img-x",
            Version = "1.0.0",
            Sha256 = new string('0', 64),
        };
        if (baseImageOverride is not null) baseImage = baseImageOverride(baseImage);

        return new Profile
        {
            SchemaVersion = "0.1.0",
            Id = "safety-policy-fixture",
            Revision = 1,
            Name = "Safety Policy Fixture",
            OsFamily = "windows",
            Isolation = new ProfileIsolation { Mode = "offline", ScopeRequired = false },
            BaseImage = baseImage,
            Resources = new ProfileResources { Vcpu = 2, MemoryMiB = 4096, DiskGiB = 40 },
            Integration = integration,
            Confirmations = ["start", "destroy"],
            Tools = [new ProfileTool { Adapter = "noop", Version = "1.0.0", Side = "host" }],
            Steps = [new ProfileStep { Id = "s1", Type = "preflight" }],
            Evidence = new ProfileEvidence { RetentionDays = 30 },
        };
    }
}
