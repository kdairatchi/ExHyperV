using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// File-based <see cref="IResearchSettingsLoader"/>. Reads each overlay file
/// under <see cref="PathConfig"/>, validates its shape, and composes a
/// <see cref="ResearchSettings"/>.
/// </summary>
/// <remarks>
/// T13b-2 ships the safety-policy overlay only. Limit-policy, allowed-values
/// and path-config overlays land in follow-up slices. Each overlay file is
/// read independently; a missing file is normal, a malformed file is a hard
/// failure.
/// </remarks>
public sealed class ResearchSettingsLoader : IResearchSettingsLoader
{
    private readonly ResearchSettings defaults;

    /// <summary>Create a loader rooted at <see cref="ResearchSettings.Default"/>.</summary>
    public ResearchSettingsLoader() : this(ResearchSettings.Default) { }

    /// <summary>Create a loader rooted at <paramref name="defaults"/>.</summary>
    public ResearchSettingsLoader(ResearchSettings defaults)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        this.defaults = defaults;
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<SettingsLoadResult>> LoadAsync(CancellationToken cancellationToken = default)
    {
        List<SettingsFileStatus> fileStatuses = [];
        List<SettingsValidationIssue> issues = [];

        ApiResponse<SafetyPolicy> safetyResult = await LoadSafetyPolicyAsync(fileStatuses, issues, cancellationToken).ConfigureAwait(false);
        if (!safetyResult.Success || safetyResult.Data is null)
            return ApiResponse<SettingsLoadResult>.Fail(safetyResult.Error!, kind: safetyResult.ErrorKind);

        ApiResponse<LimitPolicy> limitsResult = await LoadLimitPolicyAsync(fileStatuses, issues, cancellationToken).ConfigureAwait(false);
        if (!limitsResult.Success || limitsResult.Data is null)
            return ApiResponse<SettingsLoadResult>.Fail(limitsResult.Error!, kind: limitsResult.ErrorKind);

        ApiResponse<AllowedValues> allowedResult = await LoadAllowedValuesAsync(fileStatuses, issues, cancellationToken).ConfigureAwait(false);
        if (!allowedResult.Success || allowedResult.Data is null)
            return ApiResponse<SettingsLoadResult>.Fail(allowedResult.Error!, kind: allowedResult.ErrorKind);

        ResearchSettings composed = defaults with
        {
            Safety = safetyResult.Data,
            Limits = limitsResult.Data,
            Enums = allowedResult.Data,
        };
        return ApiResponse<SettingsLoadResult>.Ok(new SettingsLoadResult(composed, fileStatuses, issues));
    }

    private async Task<ApiResponse<SafetyPolicy>> LoadSafetyPolicyAsync(
        List<SettingsFileStatus> fileStatuses,
        List<SettingsValidationIssue> issues,
        CancellationToken cancellationToken)
    {
        string path = defaults.Paths.OverlaySafetyPolicy;
        if (!File.Exists(path))
        {
            fileStatuses.Add(new SettingsFileStatus(path, SettingsFileState.Absent));
            return ApiResponse<SafetyPolicy>.Ok(defaults.Safety);
        }

        SafetyPolicyFile? file;
        try
        {
            await using FileStream stream = File.OpenRead(path);
            file = await JsonSerializer.DeserializeAsync(
                stream, SettingsJsonContext.Default.SafetyPolicyFile, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            return ApiResponse<SafetyPolicy>.Fail(
                $"settings.safety.parse.failed: {path}: {ex.Message}",
                kind: ApiErrorKind.InvalidArgument, exception: ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // R-06: locked / unreadable overlay surfaces as a predictable
            // settings-layer Fail. Never fall back to defaults silently.
            return ApiResponse<SafetyPolicy>.Fail(
                $"settings.safety.read.failed: {path}: {ex.Message}",
                kind: ex is UnauthorizedAccessException ? ApiErrorKind.AccessDenied : ApiErrorKind.OperationFailed,
                exception: ex);
        }

        if (file is null)
            return ApiResponse<SafetyPolicy>.Fail(
                $"settings.safety.null: {path}: file deserialised to null.",
                kind: ApiErrorKind.InvalidArgument);

        if (file.SchemaVersion is not null && file.SchemaVersion != SafetyPolicyFile.ExpectedSchemaVersion)
            return ApiResponse<SafetyPolicy>.Fail(
                $"settings.safety.schemaVersion.unsupported: {path}: expected '{SafetyPolicyFile.ExpectedSchemaVersion}', got '{file.SchemaVersion}'.",
                kind: ApiErrorKind.Unsupported);

        Dictionary<string, ValidationSeverity> overrides = new(StringComparer.Ordinal);
        bool hadIssues = false;
        foreach (KeyValuePair<string, string> entry in file.Overrides ?? new Dictionary<string, string>())
        {
            string code = entry.Key;
            string severityName = entry.Value;

            if (SafetyPolicy.IsInvariant(code))
                return ApiResponse<SafetyPolicy>.Fail(
                    $"settings.safety.overrides.invariant: {path}: code '{code}' is invariant and cannot be overridden.",
                    kind: ApiErrorKind.InvalidArgument);

            if (!Enum.TryParse(severityName, ignoreCase: false, out ValidationSeverity severity))
            {
                issues.Add(new SettingsValidationIssue(
                    FilePath: path,
                    Pointer: $"/overrides/{code}",
                    Message: $"Unknown severity '{severityName}'. Expected one of: Error, Warning, Preference, Skipped. Override skipped."));
                hadIssues = true;
                continue;
            }

            overrides[code] = severity;
        }

        fileStatuses.Add(new SettingsFileStatus(
            path,
            hadIssues ? SettingsFileState.AppliedWithIssues : SettingsFileState.Applied));
        return ApiResponse<SafetyPolicy>.Ok(new SafetyPolicy(overrides));
    }

    private async Task<ApiResponse<LimitPolicy>> LoadLimitPolicyAsync(
        List<SettingsFileStatus> fileStatuses,
        List<SettingsValidationIssue> issues,
        CancellationToken cancellationToken)
    {
        _ = issues;
        string path = defaults.Paths.OverlayLimitPolicy;
        if (!File.Exists(path))
        {
            fileStatuses.Add(new SettingsFileStatus(path, SettingsFileState.Absent));
            return ApiResponse<LimitPolicy>.Ok(defaults.Limits);
        }

        LimitPolicyFile? file;
        try
        {
            await using FileStream stream = File.OpenRead(path);
            file = await JsonSerializer.DeserializeAsync(
                stream, SettingsJsonContext.Default.LimitPolicyFile, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            return ApiResponse<LimitPolicy>.Fail(
                $"settings.limits.parse.failed: {path}: {ex.Message}",
                kind: ApiErrorKind.InvalidArgument, exception: ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ApiResponse<LimitPolicy>.Fail(
                $"settings.limits.read.failed: {path}: {ex.Message}",
                kind: ex is UnauthorizedAccessException ? ApiErrorKind.AccessDenied : ApiErrorKind.OperationFailed,
                exception: ex);
        }

        if (file is null)
            return ApiResponse<LimitPolicy>.Fail(
                $"settings.limits.null: {path}: file deserialised to null.",
                kind: ApiErrorKind.InvalidArgument);

        if (file.SchemaVersion is not null && file.SchemaVersion != LimitPolicyFile.ExpectedSchemaVersion)
            return ApiResponse<LimitPolicy>.Fail(
                $"settings.limits.schemaVersion.unsupported: {path}: expected '{LimitPolicyFile.ExpectedSchemaVersion}', got '{file.SchemaVersion}'.",
                kind: ApiErrorKind.Unsupported);

        LimitPolicy merged = defaults.Limits with
        {
            VcpuMin = file.VcpuMin ?? defaults.Limits.VcpuMin,
            VcpuMax = file.VcpuMax ?? defaults.Limits.VcpuMax,
            MemoryMiBMin = file.MemoryMiBMin ?? defaults.Limits.MemoryMiBMin,
            MemoryMiBMax = file.MemoryMiBMax ?? defaults.Limits.MemoryMiBMax,
            DiskGiBMin = file.DiskGiBMin ?? defaults.Limits.DiskGiBMin,
            DiskGiBMax = file.DiskGiBMax ?? defaults.Limits.DiskGiBMax,
            RetentionDaysMin = file.RetentionDaysMin ?? defaults.Limits.RetentionDaysMin,
            RetentionDaysMax = file.RetentionDaysMax ?? defaults.Limits.RetentionDaysMax,
            ExtendsChainMaxDepth = file.ExtendsChainMaxDepth ?? defaults.Limits.ExtendsChainMaxDepth,
            MaxCheckpointsPerLab = file.MaxCheckpointsPerLab ?? defaults.Limits.MaxCheckpointsPerLab,
            MaxAdapterInputBytes = file.MaxAdapterInputBytes ?? defaults.Limits.MaxAdapterInputBytes,
        };

        // Invariants: every bound must be positive, every max must be ≥ its min.
        ApiResponse<LimitPolicy>? invariantFailure = CheckLimitInvariants(merged, path);
        if (invariantFailure is not null) return invariantFailure;

        fileStatuses.Add(new SettingsFileStatus(path, SettingsFileState.Applied));
        return ApiResponse<LimitPolicy>.Ok(merged);
    }

    private static ApiResponse<LimitPolicy>? CheckLimitInvariants(LimitPolicy m, string path)
    {
        (string field, int value)[] positives =
        [
            (nameof(m.VcpuMin), m.VcpuMin), (nameof(m.VcpuMax), m.VcpuMax),
            (nameof(m.MemoryMiBMin), m.MemoryMiBMin), (nameof(m.MemoryMiBMax), m.MemoryMiBMax),
            (nameof(m.DiskGiBMin), m.DiskGiBMin), (nameof(m.DiskGiBMax), m.DiskGiBMax),
            (nameof(m.RetentionDaysMin), m.RetentionDaysMin), (nameof(m.RetentionDaysMax), m.RetentionDaysMax),
            (nameof(m.ExtendsChainMaxDepth), m.ExtendsChainMaxDepth),
            (nameof(m.MaxCheckpointsPerLab), m.MaxCheckpointsPerLab),
        ];
        foreach ((string field, int value) in positives)
        {
            if (value < 1)
                return ApiResponse<LimitPolicy>.Fail(
                    $"settings.limits.{Camel(field)}.nonPositive: {path}: {field}={value} must be >= 1.",
                    kind: ApiErrorKind.InvalidArgument);
        }

        if (m.MaxAdapterInputBytes < 1)
            return ApiResponse<LimitPolicy>.Fail(
                $"settings.limits.maxAdapterInputBytes.nonPositive: {path}: MaxAdapterInputBytes={m.MaxAdapterInputBytes} must be >= 1.",
                kind: ApiErrorKind.InvalidArgument);

        (string field, int min, int max)[] ranges =
        [
            ("vcpu", m.VcpuMin, m.VcpuMax),
            ("memoryMiB", m.MemoryMiBMin, m.MemoryMiBMax),
            ("diskGiB", m.DiskGiBMin, m.DiskGiBMax),
            ("retentionDays", m.RetentionDaysMin, m.RetentionDaysMax),
        ];
        foreach ((string field, int min, int max) in ranges)
        {
            if (max < min)
                return ApiResponse<LimitPolicy>.Fail(
                    $"settings.limits.{field}.maxBelowMin: {path}: {field}Max={max} < {field}Min={min}.",
                    kind: ApiErrorKind.InvalidArgument);
        }
        return null;
    }

    private async Task<ApiResponse<AllowedValues>> LoadAllowedValuesAsync(
        List<SettingsFileStatus> fileStatuses,
        List<SettingsValidationIssue> issues,
        CancellationToken cancellationToken)
    {
        string path = defaults.Paths.OverlayAllowedValues;
        if (!File.Exists(path))
        {
            fileStatuses.Add(new SettingsFileStatus(path, SettingsFileState.Absent));
            return ApiResponse<AllowedValues>.Ok(defaults.Enums);
        }

        AllowedValuesFile? file;
        try
        {
            await using FileStream stream = File.OpenRead(path);
            file = await JsonSerializer.DeserializeAsync(
                stream, SettingsJsonContext.Default.AllowedValuesFile, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            return ApiResponse<AllowedValues>.Fail(
                $"settings.allowedValues.parse.failed: {path}: {ex.Message}",
                kind: ApiErrorKind.InvalidArgument, exception: ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ApiResponse<AllowedValues>.Fail(
                $"settings.allowedValues.read.failed: {path}: {ex.Message}",
                kind: ex is UnauthorizedAccessException ? ApiErrorKind.AccessDenied : ApiErrorKind.OperationFailed,
                exception: ex);
        }

        if (file is null)
            return ApiResponse<AllowedValues>.Fail(
                $"settings.allowedValues.null: {path}: file deserialised to null.",
                kind: ApiErrorKind.InvalidArgument);

        if (file.SchemaVersion is not null && file.SchemaVersion != AllowedValuesFile.ExpectedSchemaVersion)
            return ApiResponse<AllowedValues>.Fail(
                $"settings.allowedValues.schemaVersion.unsupported: {path}: expected '{AllowedValuesFile.ExpectedSchemaVersion}', got '{file.SchemaVersion}'.",
                kind: ApiErrorKind.Unsupported);

        AllowedValues shipped = defaults.Enums;
        IReadOnlyList<string> osFamily = shipped.OsFamily;
        IReadOnlyList<string> isolationMode = shipped.IsolationMode;
        IReadOnlyList<string> confirmations = shipped.Confirmations;
        IReadOnlyList<string> stepType = shipped.StepType;
        IReadOnlyList<string> toolSide = shipped.ToolSide;

        bool hadIssues = false;
        foreach (KeyValuePair<string, IReadOnlyList<string>> entry in file.Allowed ?? new Dictionary<string, IReadOnlyList<string>>())
        {
            string enumName = entry.Key;
            IReadOnlyList<string> values = entry.Value;

            if (values.Count == 0)
                return ApiResponse<AllowedValues>.Fail(
                    $"settings.allowedValues.{enumName}.empty: {path}: '{enumName}' list cannot be empty; delete the key to keep the default or list at least one value.",
                    kind: ApiErrorKind.InvalidArgument);

            // Built-in-dependency check: for every shipped value NOT in the
            // override list, is a shipped profile still declaring it?
            ApiResponse<AllowedValues>? removalFailure = CheckBuiltInDependencies(path, enumName, GetShippedList(shipped, enumName), values);
            if (removalFailure is not null) return removalFailure;

            switch (enumName)
            {
                case "osFamily": osFamily = values; break;
                case "isolationMode": isolationMode = values; break;
                case "confirmations": confirmations = values; break;
                case "stepType": stepType = values; break;
                case "toolSide": toolSide = values; break;
                default:
                    issues.Add(new SettingsValidationIssue(
                        FilePath: path,
                        Pointer: $"/allowed/{enumName}",
                        Message: $"Unknown enum name '{enumName}'. Expected one of: osFamily, isolationMode, confirmations, stepType, toolSide. Entry ignored."));
                    hadIssues = true;
                    break;
            }
        }

        fileStatuses.Add(new SettingsFileStatus(
            path,
            hadIssues ? SettingsFileState.AppliedWithIssues : SettingsFileState.Applied));
        return ApiResponse<AllowedValues>.Ok(new AllowedValues(osFamily, isolationMode, confirmations, stepType, toolSide));
    }

    private static IReadOnlyList<string> GetShippedList(AllowedValues shipped, string enumName) => enumName switch
    {
        "osFamily" => shipped.OsFamily,
        "isolationMode" => shipped.IsolationMode,
        "confirmations" => shipped.Confirmations,
        "stepType" => shipped.StepType,
        "toolSide" => shipped.ToolSide,
        _ => [],
    };

    private static ApiResponse<AllowedValues>? CheckBuiltInDependencies(
        string path, string enumName, IReadOnlyList<string> shipped, IReadOnlyList<string> proposed)
    {
        HashSet<string> proposedSet = new(proposed, StringComparer.Ordinal);
        foreach (string shippedValue in shipped)
        {
            if (proposedSet.Contains(shippedValue)) continue;
            if (ShippedProfileRequirements.TryGetRequiringProfile(enumName, shippedValue, out string requiringProfile))
            {
                return ApiResponse<AllowedValues>.Fail(
                    $"settings.allowedValues.builtInDependency: {path}: '{shippedValue}' cannot be removed from '{enumName}' because built-in profile '{requiringProfile}' requires it.",
                    kind: ApiErrorKind.InvalidArgument);
            }
        }
        return null;
    }

    private static string Camel(string field) => field.Length == 0 ? field : char.ToLowerInvariant(field[0]) + field[1..];
}
