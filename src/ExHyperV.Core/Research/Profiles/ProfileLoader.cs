using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>Loads built-in research profiles embedded in the Core assembly.</summary>
/// <remarks>
/// Overlay profiles from <c>%LOCALAPPDATA%\ExHyperV\Research\profiles\</c>
/// are composed on top of built-ins in ticket T2. For v0.1a this type only
/// surfaces built-ins through <see cref="GetAsync"/>.
/// </remarks>
public sealed class ProfileLoader : IResearchProfileStore
{
    private const string EmbeddedResourcePrefix = "ExHyperV.Research.Profiles.";
    private const string EmbeddedResourceSuffix = ".profile.json";

    /// <inheritdoc/>
    public IReadOnlyList<string> ListIds()
    {
        List<string> ids = [];
        foreach (string resource in typeof(ProfileLoader).Assembly.GetManifestResourceNames())
        {
            if (!resource.StartsWith(EmbeddedResourcePrefix, StringComparison.Ordinal)) continue;
            if (!resource.EndsWith(EmbeddedResourceSuffix, StringComparison.Ordinal)) continue;
            int start = EmbeddedResourcePrefix.Length;
            int length = resource.Length - start - EmbeddedResourceSuffix.Length;
            if (length > 0) ids.Add(resource.Substring(start, length));
        }
        ids.Sort(StringComparer.Ordinal);
        return ids;
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<Profile>> GetAsync(string id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return ApiResponse<Profile>.Fail("profile.id.required: profile id must not be empty.",
                kind: ApiErrorKind.InvalidArgument);

        string resourceName = EmbeddedResourcePrefix + id + EmbeddedResourceSuffix;
        using Stream? stream = typeof(ProfileLoader).Assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
            return ApiResponse<Profile>.Fail(
                $"profile.notFound: built-in profile '{id}' is not embedded in this build.",
                kind: ApiErrorKind.NotFound);

        return await LoadAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<Profile>> LoadAsync(Stream source, CancellationToken cancellationToken = default)
    {
        Profile? profile;
        try
        {
            profile = await JsonSerializer.DeserializeAsync(
                source, ProfileJsonContext.Default.Profile, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            return ApiResponse<Profile>.Fail(
                $"profile.json.malformed: {ex.Message}",
                kind: ApiErrorKind.InvalidArgument,
                exception: ex);
        }

        if (profile is null)
            return ApiResponse<Profile>.Fail(
                "profile.json.null: profile JSON deserialised to null.",
                kind: ApiErrorKind.InvalidArgument);

        ApiResponse<Profile> migrated = ProfileMigrations.Migrate(profile);
        if (!migrated.Success) return migrated;

        // Migrate returns the same Profile instance on the current version; HasData is true.
        return Validate(migrated.Data!);
    }

    /// <inheritdoc/>
    public Task<ApiResponse<JsonObject>> LoadRawAsync(string id, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return Task.FromResult(ApiResponse<JsonObject>.Fail(
                "profile.id.required: profile id must not be empty.",
                kind: ApiErrorKind.InvalidArgument));

        cancellationToken.ThrowIfCancellationRequested();

        string resourceName = EmbeddedResourcePrefix + id + EmbeddedResourceSuffix;
        using Stream? stream = typeof(ProfileLoader).Assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
            return Task.FromResult(ApiResponse<JsonObject>.Fail(
                $"profile.notFound: built-in profile '{id}' is not embedded in this build.",
                kind: ApiErrorKind.NotFound));

        try
        {
            JsonNode? node = JsonNode.Parse(stream, documentOptions: new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Skip,
            });
            if (node is not JsonObject obj)
                return Task.FromResult(ApiResponse<JsonObject>.Fail(
                    $"profile.json.notAnObject: profile '{id}' root must be a JSON object.",
                    kind: ApiErrorKind.InvalidArgument));

            return Task.FromResult(ApiResponse<JsonObject>.Ok(obj));
        }
        catch (JsonException ex)
        {
            return Task.FromResult(ApiResponse<JsonObject>.Fail(
                $"profile.json.malformed: {ex.Message}",
                kind: ApiErrorKind.InvalidArgument,
                exception: ex));
        }
    }

    /// <inheritdoc/>
    public ApiResponse<Profile> Validate(Profile profile) => Validate(profile, ResearchSettings.Default);

    /// <inheritdoc/>
    public ApiResponse<Profile> Validate(Profile profile, ResearchSettings settings)
    {
        IReadOnlyList<ProfileValidationFinding> findings = ProfileValidator.Validate(profile, settings);

        // Only Error-severity findings block load. Warning/Preference findings
        // are surfaced via ValidateAll; they do not fail the response.
        int errorIndex = -1;
        int errorCount = 0;
        for (int i = 0; i < findings.Count; i++)
        {
            if (findings[i].Severity == ValidationSeverity.Error)
            {
                if (errorIndex < 0) errorIndex = i;
                errorCount++;
            }
        }

        if (errorCount == 0) return ApiResponse<Profile>.Ok(profile);

        ProfileValidationFinding first = findings[errorIndex];
        string message = errorCount == 1
            ? $"{first.Code}: {first.Message}"
            : $"{first.Code}: {first.Message} (+{errorCount - 1} more)";

        return ApiResponse<Profile>.Fail(message, kind: ApiErrorKind.InvalidArgument);
    }

    /// <inheritdoc/>
    public IReadOnlyList<ProfileValidationFinding> ValidateAll(Profile profile, ResearchSettings? settings = null)
        => ProfileValidator.Validate(profile, settings ?? ResearchSettings.Default);
}
