using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace ExHyperV.Research;

/// <summary>
/// Hand-rolled profile validator parameterised on <see cref="ResearchSettings"/>.
/// One method per rule; each rule declares a default severity that the policy
/// may override (invariant codes excepted).
/// </summary>
/// <remarks>
/// See ADR-003 (no third-party JSON Schema runtime) and ADR-007 (flat
/// <c>ExHyperV.Research</c> namespace). Rule codes follow
/// <c>profile.&lt;field&gt;.&lt;rule&gt;</c>; UI toggles and policy files key
/// off them so they are stable across releases.
/// </remarks>
internal static partial class ProfileValidator
{
    public static IReadOnlyList<ProfileValidationFinding> Validate(Profile profile, ResearchSettings settings)
    {
        List<ProfileValidationFinding> findings = [];

        ValidateId(profile, settings, findings);
        ValidateRevision(profile, settings, findings);
        ValidateName(profile, settings, findings);
        ValidateOsFamily(profile, settings, findings);
        ValidateExtends(profile, settings, findings);
        ValidateIsolation(profile, settings, findings);
        ValidateBaseImage(profile, settings, findings);
        ValidateResources(profile, settings, findings);
        ValidateIntegration(profile, settings, findings);
        ValidateConfirmations(profile, settings, findings);
        ValidateTools(profile, settings, findings);
        ValidateSteps(profile, settings, findings);
        ValidateEvidence(profile, settings, findings);

        return findings;
    }

    private static void Emit(
        List<ProfileValidationFinding> findings,
        ResearchSettings settings,
        string code,
        string path,
        string message,
        ValidationSeverity declared = ValidationSeverity.Error)
    {
        ValidationSeverity resolved = settings.Safety.GetSeverity(code, declared);
        if (resolved == ValidationSeverity.Skipped) return;
        findings.Add(new ProfileValidationFinding(code, path, message, resolved));
    }

    private static void ValidateId(Profile profile, ResearchSettings settings, List<ProfileValidationFinding> findings)
    {
        if (string.IsNullOrEmpty(profile.Id))
        {
            Emit(findings, settings, "profile.id.required", "/id", "Profile 'id' is required.");
            return;
        }
        if (!IdRegex().IsMatch(profile.Id))
            Emit(findings, settings, "profile.id.pattern", "/id",
                $"Profile 'id' must match pattern ^[a-z0-9][a-z0-9-]{{2,63}}$ (got '{profile.Id}').");
    }

    private static void ValidateRevision(Profile profile, ResearchSettings settings, List<ProfileValidationFinding> findings)
    {
        if (profile.Revision < 1)
            Emit(findings, settings, "profile.revision.minimum", "/revision",
                $"Profile 'revision' must be an integer >= 1 (got {profile.Revision}).");
    }

    private static void ValidateName(Profile profile, ResearchSettings settings, List<ProfileValidationFinding> findings)
    {
        if (string.IsNullOrWhiteSpace(profile.Name))
            Emit(findings, settings, "profile.name.required", "/name", "Profile 'name' is required.");
    }

    private static void ValidateOsFamily(Profile profile, ResearchSettings settings, List<ProfileValidationFinding> findings)
    {
        if (string.IsNullOrEmpty(profile.OsFamily))
        {
            Emit(findings, settings, "profile.osFamily.required", "/osFamily", "Profile 'osFamily' is required.");
            return;
        }
        if (!settings.Enums.AllowsOsFamily(profile.OsFamily))
            Emit(findings, settings, "profile.osFamily.enum", "/osFamily",
                $"Profile 'osFamily' is not in the allowed set (got '{profile.OsFamily}').");
    }

    private static void ValidateExtends(Profile profile, ResearchSettings settings, List<ProfileValidationFinding> findings)
    {
        if (profile.Extends is null) return;
        if (!IdRegex().IsMatch(profile.Extends))
            Emit(findings, settings, "profile.extends.pattern", "/extends",
                $"Profile 'extends' must match the id pattern (got '{profile.Extends}').");
    }

    private static void ValidateIsolation(Profile profile, ResearchSettings settings, List<ProfileValidationFinding> findings)
    {
        if (string.IsNullOrEmpty(profile.Isolation.Mode))
        {
            Emit(findings, settings, "profile.isolation.mode.required", "/isolation/mode",
                "Profile 'isolation.mode' is required.");
            return;
        }
        if (!settings.Enums.AllowsIsolationMode(profile.Isolation.Mode))
            Emit(findings, settings, "profile.isolation.mode.enum", "/isolation/mode",
                $"Profile 'isolation.mode' is not in the allowed set (got '{profile.Isolation.Mode}').");
    }

    private static void ValidateBaseImage(Profile profile, ResearchSettings settings, List<ProfileValidationFinding> findings)
    {
        if (string.IsNullOrEmpty(profile.BaseImage.Id))
            Emit(findings, settings, "profile.baseImage.id.required", "/baseImage/id",
                "Profile 'baseImage.id' is required.");

        if (string.IsNullOrEmpty(profile.BaseImage.Version))
            Emit(findings, settings, "profile.baseImage.version.required", "/baseImage/version",
                "Profile 'baseImage.version' is required.");

        if (string.IsNullOrEmpty(profile.BaseImage.Sha256))
        {
            Emit(findings, settings, "profile.baseImage.sha256.required", "/baseImage/sha256",
                "Profile 'baseImage.sha256' is required.");
            return;
        }
        if (!Sha256Regex().IsMatch(profile.BaseImage.Sha256))
            Emit(findings, settings, "profile.baseImage.sha256.pattern", "/baseImage/sha256",
                $"Profile 'baseImage.sha256' must be a 64-character lowercase hex SHA-256 (got '{profile.BaseImage.Sha256}'). Overlay this profile with a real image hash before use.");
    }

    private static void ValidateResources(Profile profile, ResearchSettings settings, List<ProfileValidationFinding> findings)
    {
        LimitPolicy limits = settings.Limits;

        if (profile.Resources.Vcpu < limits.VcpuMin || profile.Resources.Vcpu > limits.VcpuMax)
            Emit(findings, settings, "profile.resources.vcpu.range", "/resources/vcpu",
                $"Profile 'resources.vcpu' must be between {limits.VcpuMin} and {limits.VcpuMax} (got {profile.Resources.Vcpu}).");

        if (profile.Resources.MemoryMiB < limits.MemoryMiBMin || profile.Resources.MemoryMiB > limits.MemoryMiBMax)
            Emit(findings, settings, "profile.resources.memoryMiB.range", "/resources/memoryMiB",
                $"Profile 'resources.memoryMiB' must be between {limits.MemoryMiBMin} and {limits.MemoryMiBMax} MiB (got {profile.Resources.MemoryMiB}).");

        if (profile.Resources.DiskGiB < limits.DiskGiBMin || profile.Resources.DiskGiB > limits.DiskGiBMax)
            Emit(findings, settings, "profile.resources.diskGiB.range", "/resources/diskGiB",
                $"Profile 'resources.diskGiB' must be between {limits.DiskGiBMin} and {limits.DiskGiBMax} GiB (got {profile.Resources.DiskGiB}).");
    }

    private static void ValidateIntegration(Profile profile, ResearchSettings settings, List<ProfileValidationFinding> findings)
    {
        if (profile.Isolation.Mode != "offline") return;

        if (profile.Integration.Clipboard)
            Emit(findings, settings, "profile.integration.clipboard.offlineConst", "/integration/clipboard",
                "Profile 'integration.clipboard' must be false when isolation.mode='offline'.");

        if (profile.Integration.Usb)
            Emit(findings, settings, "profile.integration.usb.offlineConst", "/integration/usb",
                "Profile 'integration.usb' must be false when isolation.mode='offline'.");

        if (profile.Integration.HostMounts.Count > 0)
            Emit(findings, settings, "profile.integration.hostMounts.offlineEmpty", "/integration/hostMounts",
                "Profile 'integration.hostMounts' must be empty when isolation.mode='offline'.");

        if (profile.Integration.Passthrough.Count > 0)
            Emit(findings, settings, "profile.integration.passthrough.offlineEmpty", "/integration/passthrough",
                "Profile 'integration.passthrough' must be empty when isolation.mode='offline'.");

        if (profile.Integration.EnhancedSession == true)
            Emit(findings, settings, "profile.integration.enhancedSession.offlineConst", "/integration/enhancedSession",
                "Profile 'integration.enhancedSession' must be false (or omitted) when isolation.mode='offline'.");
    }

    private static void ValidateConfirmations(Profile profile, ResearchSettings settings, List<ProfileValidationFinding> findings)
    {
        if (profile.Isolation.Mode == "networked")
        {
            if (profile.Confirmations is null || !profile.Confirmations.Contains("network"))
                Emit(findings, settings, "profile.confirmations.networkRequired", "/confirmations",
                    "Profile 'confirmations' must contain 'network' when isolation.mode='networked'.");
        }

        if (profile.Confirmations is null) return;

        HashSet<string> seen = new(System.StringComparer.Ordinal);
        for (int index = 0; index < profile.Confirmations.Count; index++)
        {
            string name = profile.Confirmations[index];
            if (!settings.Enums.AllowsConfirmation(name))
                Emit(findings, settings, "profile.confirmations.item.enum", $"/confirmations/{index}",
                    $"Profile 'confirmations[{index}]' is not in the allowed set (got '{name}').");
            if (!seen.Add(name))
                Emit(findings, settings, "profile.confirmations.unique", $"/confirmations/{index}",
                    $"Profile 'confirmations[{index}]' is a duplicate of an earlier entry ('{name}').");
        }
    }

    private static void ValidateTools(Profile profile, ResearchSettings settings, List<ProfileValidationFinding> findings)
    {
        if (profile.Tools is null) return;
        for (int index = 0; index < profile.Tools.Count; index++)
        {
            ProfileTool tool = profile.Tools[index];
            if (string.IsNullOrEmpty(tool.Adapter))
                Emit(findings, settings, "profile.tools.item.adapter.required", $"/tools/{index}/adapter",
                    $"Profile 'tools[{index}].adapter' is required.");
            if (string.IsNullOrEmpty(tool.Version))
                Emit(findings, settings, "profile.tools.item.version.required", $"/tools/{index}/version",
                    $"Profile 'tools[{index}].version' is required.");
            if (string.IsNullOrEmpty(tool.Side))
                Emit(findings, settings, "profile.tools.item.side.required", $"/tools/{index}/side",
                    $"Profile 'tools[{index}].side' is required.");
            else if (!settings.Enums.AllowsToolSide(tool.Side))
                Emit(findings, settings, "profile.tools.item.side.enum", $"/tools/{index}/side",
                    $"Profile 'tools[{index}].side' is not in the allowed set (got '{tool.Side}').");

            if (tool.Verify?.Sha256 is { Length: > 0 } sha && !Sha256Regex().IsMatch(sha))
                Emit(findings, settings, "profile.tools.item.verify.sha256.pattern", $"/tools/{index}/verify/sha256",
                    $"Profile 'tools[{index}].verify.sha256' must be a 64-character lowercase hex SHA-256 (got '{sha}').");
        }
    }

    private static void ValidateSteps(Profile profile, ResearchSettings settings, List<ProfileValidationFinding> findings)
    {
        if (profile.Steps.Count == 0)
        {
            Emit(findings, settings, "profile.steps.minItems", "/steps", "Profile 'steps' must contain at least one entry.");
            return;
        }
        HashSet<string> stepIds = new(System.StringComparer.Ordinal);
        for (int index = 0; index < profile.Steps.Count; index++)
        {
            ProfileStep step = profile.Steps[index];
            if (string.IsNullOrEmpty(step.Id))
                Emit(findings, settings, "profile.steps.item.id.required", $"/steps/{index}/id",
                    $"Profile 'steps[{index}].id' is required.");
            else if (!stepIds.Add(step.Id))
                Emit(findings, settings, "profile.steps.item.id.unique", $"/steps/{index}/id",
                    $"Profile 'steps[{index}].id' ('{step.Id}') is a duplicate of an earlier step id.");

            if (string.IsNullOrEmpty(step.Type))
                Emit(findings, settings, "profile.steps.item.type.required", $"/steps/{index}/type",
                    $"Profile 'steps[{index}].type' is required.");
            else if (!settings.Enums.AllowsStepType(step.Type))
                Emit(findings, settings, "profile.steps.item.type.enum", $"/steps/{index}/type",
                    $"Profile 'steps[{index}].type' is not in the allowed set (got '{step.Type}').");
        }
    }

    private static void ValidateEvidence(Profile profile, ResearchSettings settings, List<ProfileValidationFinding> findings)
    {
        if (profile.Evidence?.RetentionDays is not { } retention) return;
        LimitPolicy limits = settings.Limits;
        if (retention < limits.RetentionDaysMin || retention > limits.RetentionDaysMax)
            Emit(findings, settings, "profile.evidence.retentionDays.range", "/evidence/retentionDays",
                $"Profile 'evidence.retentionDays' must be between {limits.RetentionDaysMin} and {limits.RetentionDaysMax} (got {retention}).");
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{2,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdRegex();

    [GeneratedRegex("^[a-f0-9]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Sha256Regex();
}
