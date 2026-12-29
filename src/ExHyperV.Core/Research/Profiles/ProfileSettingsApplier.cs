using System;
using System.Collections.Generic;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// Composes a profile's optional <see cref="ProfileSettings"/> overlay onto
/// the loaded global <see cref="ResearchSettings"/>, enforcing the
/// tighten-only invariant.
/// </summary>
/// <remarks>
/// Validation order (T13b-3 design decision): the profile validates against
/// <i>global</i> settings; <i>then</i> its overlay applies to downstream
/// runs/labs. This method is called by the resolver once the profile has
/// passed structural validation, and produces the <c>EffectiveSettings</c>
/// pinned on the <see cref="ResolvedProfile"/>.
/// </remarks>
internal static class ProfileSettingsApplier
{
    /// <summary>
    /// Apply <paramref name="overlay"/> on top of <paramref name="global"/>.
    /// Returns the effective settings on success; fails hard on any
    /// loosening attempt.
    /// </summary>
    public static ApiResponse<ResearchSettings> ApplyTightenOnly(ProfileSettings? overlay, ResearchSettings global)
    {
        ArgumentNullException.ThrowIfNull(global);
        if (overlay is null) return ApiResponse<ResearchSettings>.Ok(global);

        // Safety: reserved — refuse non-empty until declared severities exist.
        if (overlay.Safety is { Overrides.Count: > 0 })
            return ApiResponse<ResearchSettings>.Fail(
                "profile.settings.safety.notSupported: v0.1 does not support profile-level safety overrides; use the global safety-policy.json overlay.",
                kind: ApiErrorKind.Unsupported);

        // Limits: narrow-only.
        ApiResponse<LimitPolicy> limits = TightenLimits(overlay.Limits, global.Limits);
        if (!limits.Success || limits.Data is null)
            return ApiResponse<ResearchSettings>.Fail(limits.Error!, kind: limits.ErrorKind);

        // Allowed: subset-only.
        ApiResponse<AllowedValues> allowed = TightenAllowed(overlay.Allowed, global.Enums);
        if (!allowed.Success || allowed.Data is null)
            return ApiResponse<ResearchSettings>.Fail(allowed.Error!, kind: allowed.ErrorKind);

        return ApiResponse<ResearchSettings>.Ok(global with
        {
            Limits = limits.Data,
            Enums = allowed.Data,
        });
    }

    private static ApiResponse<LimitPolicy> TightenLimits(ProfileLimitOverlay? overlay, LimitPolicy global)
    {
        if (overlay is null) return ApiResponse<LimitPolicy>.Ok(global);

        // Min may only RISE (equal-or-higher); Max may only FALL (equal-or-lower).
        ApiResponse<LimitPolicy>? err;
        if ((err = CheckMinRisesOnly("vcpuMin", overlay.VcpuMin, global.VcpuMin)) is not null) return err;
        if ((err = CheckMinRisesOnly("memoryMiBMin", overlay.MemoryMiBMin, global.MemoryMiBMin)) is not null) return err;
        if ((err = CheckMinRisesOnly("diskGiBMin", overlay.DiskGiBMin, global.DiskGiBMin)) is not null) return err;
        if ((err = CheckMinRisesOnly("retentionDaysMin", overlay.RetentionDaysMin, global.RetentionDaysMin)) is not null) return err;

        if ((err = CheckMaxFallsOnly("vcpuMax", overlay.VcpuMax, global.VcpuMax)) is not null) return err;
        if ((err = CheckMaxFallsOnly("memoryMiBMax", overlay.MemoryMiBMax, global.MemoryMiBMax)) is not null) return err;
        if ((err = CheckMaxFallsOnly("diskGiBMax", overlay.DiskGiBMax, global.DiskGiBMax)) is not null) return err;
        if ((err = CheckMaxFallsOnly("retentionDaysMax", overlay.RetentionDaysMax, global.RetentionDaysMax)) is not null) return err;
        if ((err = CheckMaxFallsOnly("extendsChainMaxDepth", overlay.ExtendsChainMaxDepth, global.ExtendsChainMaxDepth)) is not null) return err;
        if ((err = CheckMaxFallsOnly("maxCheckpointsPerLab", overlay.MaxCheckpointsPerLab, global.MaxCheckpointsPerLab)) is not null) return err;
        if ((err = CheckMaxFallsOnlyLong("maxAdapterInputBytes", overlay.MaxAdapterInputBytes, global.MaxAdapterInputBytes)) is not null) return err;

        LimitPolicy merged = global with
        {
            VcpuMin = overlay.VcpuMin ?? global.VcpuMin,
            VcpuMax = overlay.VcpuMax ?? global.VcpuMax,
            MemoryMiBMin = overlay.MemoryMiBMin ?? global.MemoryMiBMin,
            MemoryMiBMax = overlay.MemoryMiBMax ?? global.MemoryMiBMax,
            DiskGiBMin = overlay.DiskGiBMin ?? global.DiskGiBMin,
            DiskGiBMax = overlay.DiskGiBMax ?? global.DiskGiBMax,
            RetentionDaysMin = overlay.RetentionDaysMin ?? global.RetentionDaysMin,
            RetentionDaysMax = overlay.RetentionDaysMax ?? global.RetentionDaysMax,
            ExtendsChainMaxDepth = overlay.ExtendsChainMaxDepth ?? global.ExtendsChainMaxDepth,
            MaxCheckpointsPerLab = overlay.MaxCheckpointsPerLab ?? global.MaxCheckpointsPerLab,
            MaxAdapterInputBytes = overlay.MaxAdapterInputBytes ?? global.MaxAdapterInputBytes,
        };
        return ApiResponse<LimitPolicy>.Ok(merged);
    }

    private static ApiResponse<LimitPolicy>? CheckMaxFallsOnlyLong(string field, long? proposed, long global)
    {
        if (proposed is null) return null;
        if (proposed.Value > global)
            return ApiResponse<LimitPolicy>.Fail(
                $"profile.settings.limits.{field}.loosenRefused: profile proposes {field}={proposed.Value}, above global {global}. A profile may only lower maximums.",
                kind: ApiErrorKind.InvalidArgument);
        return null;
    }

    private static ApiResponse<LimitPolicy>? CheckMinRisesOnly(string field, int? proposed, int global)
    {
        if (proposed is null) return null;
        if (proposed.Value < global)
            return ApiResponse<LimitPolicy>.Fail(
                $"profile.settings.limits.{field}.loosenRefused: profile proposes {field}={proposed.Value}, below global {global}. A profile may only raise minimums.",
                kind: ApiErrorKind.InvalidArgument);
        return null;
    }

    private static ApiResponse<LimitPolicy>? CheckMaxFallsOnly(string field, int? proposed, int global)
    {
        if (proposed is null) return null;
        if (proposed.Value > global)
            return ApiResponse<LimitPolicy>.Fail(
                $"profile.settings.limits.{field}.loosenRefused: profile proposes {field}={proposed.Value}, above global {global}. A profile may only lower maximums.",
                kind: ApiErrorKind.InvalidArgument);
        return null;
    }

    private static ApiResponse<AllowedValues> TightenAllowed(ProfileAllowedOverlay? overlay, AllowedValues global)
    {
        if (overlay is null || overlay.Lists is null || overlay.Lists.Count == 0)
            return ApiResponse<AllowedValues>.Ok(global);

        AllowedValues next = global;
        foreach (KeyValuePair<string, IReadOnlyList<string>> entry in overlay.Lists)
        {
            string enumName = entry.Key;
            IReadOnlyList<string> proposed = entry.Value;
            IReadOnlyList<string> globalList = GetList(global, enumName);
            if (globalList.Count == 0)
                return ApiResponse<AllowedValues>.Fail(
                    $"profile.settings.allowed.{enumName}.unknown: enum '{enumName}' is not a recognised allowed-values key.",
                    kind: ApiErrorKind.InvalidArgument);

            HashSet<string> globalSet = new(globalList, StringComparer.Ordinal);
            foreach (string value in proposed)
            {
                if (!globalSet.Contains(value))
                    return ApiResponse<AllowedValues>.Fail(
                        $"profile.settings.allowed.{enumName}.loosenRefused: profile adds value '{value}' to '{enumName}', which global settings do not allow. A profile may only remove values, not add them.",
                        kind: ApiErrorKind.InvalidArgument);
            }

            next = ReplaceList(next, enumName, proposed);
        }
        return ApiResponse<AllowedValues>.Ok(next);
    }

    private static IReadOnlyList<string> GetList(AllowedValues a, string enumName) => enumName switch
    {
        "osFamily" => a.OsFamily,
        "isolationMode" => a.IsolationMode,
        "confirmations" => a.Confirmations,
        "stepType" => a.StepType,
        "toolSide" => a.ToolSide,
        _ => [],
    };

    private static AllowedValues ReplaceList(AllowedValues a, string enumName, IReadOnlyList<string> values) => enumName switch
    {
        "osFamily" => a with { OsFamily = values },
        "isolationMode" => a with { IsolationMode = values },
        "confirmations" => a with { Confirmations = values },
        "stepType" => a with { StepType = values },
        "toolSide" => a with { ToolSide = values },
        _ => a,
    };
}
