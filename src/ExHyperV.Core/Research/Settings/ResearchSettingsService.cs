using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// File-backed <see cref="IResearchSettingsService"/>. Reads via
/// <see cref="ResearchSettingsLoader"/>; writes partial diffs to the
/// corresponding overlay files, validating each merged result by piping it
/// back through the loader before persisting.
/// </summary>
public sealed class ResearchSettingsService : IResearchSettingsService
{
    private readonly ResearchSettings defaults;
    private readonly ResearchSettingsLoader loader;

    /// <summary>Create a service rooted at <see cref="ResearchSettings.Default"/>.</summary>
    public ResearchSettingsService() : this(ResearchSettings.Default) { }

    /// <summary>Create a service rooted at <paramref name="defaults"/>.</summary>
    public ResearchSettingsService(ResearchSettings defaults)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        this.defaults = defaults;
        this.loader = new ResearchSettingsLoader(defaults);
    }

    /// <inheritdoc/>
    public Task<ApiResponse<SettingsLoadResult>> LoadAsync(CancellationToken cancellationToken = default)
        => loader.LoadAsync(cancellationToken);

    /// <inheritdoc/>
    public async Task<ApiResponse<SettingsLoadResult>> SetSafetyOverrideAsync(string code, ValidationSeverity severity, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code))
            return ApiResponse<SettingsLoadResult>.Fail("settings.safety.code.required: code must not be empty.",
                kind: ApiErrorKind.InvalidArgument);
        if (SafetyPolicy.IsInvariant(code))
            return ApiResponse<SettingsLoadResult>.Fail(
                $"settings.safety.overrides.invariant: code '{code}' is invariant and cannot be overridden.",
                kind: ApiErrorKind.InvalidArgument);

        return await ModifySafetyFileAsync(
            overrides =>
            {
                overrides[code] = severity.ToString();
                return true;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<SettingsLoadResult>> RemoveSafetyOverrideAsync(string code, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code))
            return ApiResponse<SettingsLoadResult>.Fail("settings.safety.code.required: code must not be empty.",
                kind: ApiErrorKind.InvalidArgument);

        return await ModifySafetyFileAsync(
            overrides => overrides.Remove(code),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<SettingsLoadResult>> SetAllowedValuesAsync(string enumName, IReadOnlyList<string> values, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (string.IsNullOrWhiteSpace(enumName))
            return ApiResponse<SettingsLoadResult>.Fail("settings.allowedValues.enum.required: enumName must not be empty.",
                kind: ApiErrorKind.InvalidArgument);

        string path = defaults.Paths.OverlayAllowedValues;
        IDictionary<string, IReadOnlyList<string>> lists = await ReadAllowedListsAsync(path, cancellationToken).ConfigureAwait(false);
        lists[enumName] = values;

        AllowedValuesFile merged = new(
            SchemaVersion: AllowedValuesFile.ExpectedSchemaVersion,
            Allowed: new Dictionary<string, IReadOnlyList<string>>(lists, StringComparer.Ordinal));

        ApiResponse writeResult = await WriteValidatedAsync(path, merged, SettingsJsonContext.Default.AllowedValuesFile, cancellationToken).ConfigureAwait(false);
        if (!writeResult.Success)
            return ApiResponse<SettingsLoadResult>.Fail(writeResult.Error!, kind: writeResult.ErrorKind);

        return await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public Task<ApiResponse<SettingsResetResult>> ResetAsync(CancellationToken cancellationToken = default)
    {
        _ = cancellationToken;
        List<string> deleted = [];
        List<string> absent = [];
        foreach (string path in OverlayFiles())
        {
            if (File.Exists(path))
            {
                try { File.Delete(path); deleted.Add(path); }
                catch (IOException ex)
                {
                    return Task.FromResult(ApiResponse<SettingsResetResult>.Fail(
                        $"settings.reset.deleteFailed: {path}: {ex.Message}",
                        kind: ApiErrorKind.OperationFailed, exception: ex));
                }
                catch (UnauthorizedAccessException ex)
                {
                    return Task.FromResult(ApiResponse<SettingsResetResult>.Fail(
                        $"settings.reset.accessDenied: {path}: {ex.Message}",
                        kind: ApiErrorKind.AccessDenied, exception: ex));
                }
            }
            else
            {
                absent.Add(path);
            }
        }
        return Task.FromResult(ApiResponse<SettingsResetResult>.Ok(new SettingsResetResult(deleted, absent)));
    }

    private IEnumerable<string> OverlayFiles()
    {
        yield return defaults.Paths.OverlaySafetyPolicy;
        yield return defaults.Paths.OverlayLimitPolicy;
        yield return defaults.Paths.OverlayAllowedValues;
    }

    private async Task<ApiResponse<SettingsLoadResult>> ModifySafetyFileAsync(Func<IDictionary<string, string>, bool> mutate, CancellationToken cancellationToken)
    {
        string path = defaults.Paths.OverlaySafetyPolicy;
        IDictionary<string, string> overrides = await ReadSafetyOverridesAsync(path, cancellationToken).ConfigureAwait(false);
        if (!mutate(overrides))
        {
            // No-op mutation (e.g. remove of absent key): return a fresh load without writing.
            return await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
        }

        SafetyPolicyFile merged = new(
            SchemaVersion: SafetyPolicyFile.ExpectedSchemaVersion,
            Overrides: new Dictionary<string, string>(overrides, StringComparer.Ordinal));

        ApiResponse writeResult = await WriteValidatedAsync(path, merged, SettingsJsonContext.Default.SafetyPolicyFile, cancellationToken).ConfigureAwait(false);
        if (!writeResult.Success)
            return ApiResponse<SettingsLoadResult>.Fail(writeResult.Error!, kind: writeResult.ErrorKind);

        return await loader.LoadAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<IDictionary<string, string>> ReadSafetyOverridesAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path)) return new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            await using FileStream stream = File.OpenRead(path);
            SafetyPolicyFile? file = await JsonSerializer.DeserializeAsync(
                stream, SettingsJsonContext.Default.SafetyPolicyFile, cancellationToken).ConfigureAwait(false);
            if (file?.Overrides is null) return new Dictionary<string, string>(StringComparer.Ordinal);
            return new Dictionary<string, string>(file.Overrides, StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            // A malformed existing file would have made the previous load fail; writing
            // on top would replace it. Start from empty to avoid propagating a broken
            // state; the subsequent load will succeed because we re-serialise cleanly.
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }

    private async Task<IDictionary<string, IReadOnlyList<string>>> ReadAllowedListsAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path)) return new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        try
        {
            await using FileStream stream = File.OpenRead(path);
            AllowedValuesFile? file = await JsonSerializer.DeserializeAsync(
                stream, SettingsJsonContext.Default.AllowedValuesFile, cancellationToken).ConfigureAwait(false);
            if (file?.Allowed is null) return new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
            return new Dictionary<string, IReadOnlyList<string>>(file.Allowed, StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            return new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        }
    }

    private async Task<ApiResponse> WriteValidatedAsync<T>(string path, T content, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> typeInfo, CancellationToken cancellationToken)
    {
        // Validate-before-swap. Previous implementation briefly swapped the new
        // file in, ran the loader, and restored a backup on failure — leaving
        // a short window where another reader could see the unvalidated state.
        // Current flow: write to .pending, validate .pending via a scoped
        // loader with .pending substituted for the overlay path, and only
        // atomically rename when the validation passes. No .previous backup is
        // needed because the live overlay is never replaced by an unvalidated
        // file.
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        string pendingPath = path + ".pending";
        try
        {
            await using (FileStream stream = File.Create(pendingPath))
            {
                await JsonSerializer.SerializeAsync(stream, content, typeInfo, cancellationToken).ConfigureAwait(false);
            }

            ApiResponse validation = await ValidatePendingAsync(path, pendingPath, cancellationToken).ConfigureAwait(false);
            if (!validation.Success)
            {
                try { File.Delete(pendingPath); } catch { /* best-effort */ }
                return ApiResponse.Fail(
                    $"settings.write.validationFailed: {validation.Error}",
                    kind: validation.ErrorKind);
            }

            File.Move(pendingPath, path, overwrite: true);
            return ApiResponse.Ok();
        }
        catch (IOException ex)
        {
            try { if (File.Exists(pendingPath)) File.Delete(pendingPath); } catch { /* best-effort */ }
            return ApiResponse.Fail($"settings.write.failed: {path}: {ex.Message}",
                kind: ApiErrorKind.OperationFailed, exception: ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            try { if (File.Exists(pendingPath)) File.Delete(pendingPath); } catch { /* best-effort */ }
            return ApiResponse.Fail($"settings.write.accessDenied: {path}: {ex.Message}",
                kind: ApiErrorKind.AccessDenied, exception: ex);
        }
    }

    private async Task<ApiResponse> ValidatePendingAsync(string livePath, string pendingPath, CancellationToken cancellationToken)
    {
        // Build a scoped PathConfig where the policy under test points at the
        // pending file and the other two policies keep their live paths. A
        // local loader runs the full validation pipeline against this scoped
        // settings, so the loader's hard-fail rules (parse, schema, invariants,
        // built-in dependencies) apply identically to the pending content.
        PathConfig scoped = defaults.Paths;
        if (livePath == defaults.Paths.OverlaySafetyPolicy)
            scoped = scoped with { OverlaySafetyPolicy = pendingPath };
        else if (livePath == defaults.Paths.OverlayLimitPolicy)
            scoped = scoped with { OverlayLimitPolicy = pendingPath };
        else if (livePath == defaults.Paths.OverlayAllowedValues)
            scoped = scoped with { OverlayAllowedValues = pendingPath };

        ResearchSettingsLoader scopedLoader = new(defaults with { Paths = scoped });
        ApiResponse<SettingsLoadResult> result = await scopedLoader.LoadAsync(cancellationToken).ConfigureAwait(false);
        return result.Success ? ApiResponse.Ok() : ApiResponse.Fail(result.Error!, kind: result.ErrorKind);
    }
}
