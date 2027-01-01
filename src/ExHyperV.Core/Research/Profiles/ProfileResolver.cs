using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// Composes a <see cref="Profile"/> against its <see cref="Profile.Extends"/>
/// chain, produces a canonical-JSON SHA-256, and validates the final result.
/// </summary>
/// <remarks>
/// Composition rules:
/// <list type="bullet">
/// <item><b>Objects</b> deep-merge (child property overrides parent at the same key path).</item>
/// <item><b>Arrays</b> append parent then child. If any child element is an object
/// carrying <c>"replace": true</c>, the parent array is wiped and only the child's
/// elements are kept (with the <c>replace</c> marker stripped).</item>
/// <item><b>Scalars</b>: child replaces parent.</item>
/// <item><b>Null</b> in child: removes the parent's key from the result.</item>
/// </list>
/// Chain depth is bounded by <see cref="LimitPolicy.ExtendsChainMaxDepth"/> on
/// the injected <see cref="ResearchSettings"/>.
/// </remarks>
public sealed class ProfileResolver
{
    private readonly IResearchProfileStore store;
    private readonly ResearchSettings? frozenSettings;
    private readonly IResearchSettingsAccessor? accessor;

    /// <summary>Create a resolver with system-default settings.</summary>
    /// <remarks>
    /// Policy drift is immaterial for this path: callers that need to observe
    /// overlay writes without a process restart must use the accessor-aware
    /// internal constructor (R-06 wires this via DI in production).
    /// </remarks>
    public ProfileResolver(IResearchProfileStore store)
        : this(store, ResearchSettings.Default) { }

    /// <summary>Create a resolver with explicit <paramref name="settings"/>.</summary>
    /// <remarks>
    /// Policy drift is immaterial for this path: the pinned
    /// <paramref name="settings"/> are used for every <see cref="ResolveAsync"/>
    /// call made through this instance.
    /// </remarks>
    public ProfileResolver(IResearchProfileStore store, ResearchSettings settings)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(settings);
        this.store = store;
        this.frozenSettings = settings;
        this.accessor = null;
    }

    /// <summary>
    /// R-06: resolver backed by a settings accessor. Each
    /// <see cref="ResolveAsync"/> call loads a fresh validated snapshot at
    /// operation start and uses it for the duration of that operation —
    /// so an MCP safety override written between resolves is observable on
    /// the next resolve without a process restart, and a mid-resolve write
    /// does not retroactively change the decision for the current resolve.
    /// </summary>
    internal ProfileResolver(IResearchProfileStore store, IResearchSettingsAccessor accessor)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(accessor);
        this.store = store;
        this.frozenSettings = null;
        this.accessor = accessor;
    }

    /// <summary>Resolve the profile with id <paramref name="id"/>.</summary>
    /// <remarks>
    /// Walks the <c>extends</c> chain root-first, deep-merges, serialises to
    /// canonical JSON (see <see cref="CanonicalProfileJson"/>), computes the
    /// SHA-256 of the canonical bytes, and re-validates the composed profile
    /// against the resolver's <see cref="ResearchSettings"/>.
    /// </remarks>
    public async Task<ApiResponse<ResolvedProfile>> ResolveAsync(
        string id,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id))
            return ApiResponse<ResolvedProfile>.Fail(
                "profile.id.required: profile id must not be empty.",
                kind: ApiErrorKind.InvalidArgument);

        // R-06: single accessor read at operation start — the snapshot is
        // immutable for this resolve, even if an overlay is written while
        // we are composing.
        ResearchSettings operationSettings;
        if (accessor is not null)
        {
            ApiResponse<ResearchSettings> loaded = await accessor.GetCurrentAsync(cancellationToken).ConfigureAwait(false);
            if (!loaded.Success || loaded.Data is null)
                return ApiResponse<ResolvedProfile>.Fail(loaded.Error!, kind: loaded.ErrorKind, exception: loaded.Exception);
            operationSettings = loaded.Data;
        }
        else
        {
            operationSettings = frozenSettings!;
        }

        HashSet<string> visited = new(StringComparer.Ordinal);
        List<string> chain = [];

        ApiResponse<JsonObject> composed = await ComposeAsync(id, visited, chain, depth: 0, operationSettings, cancellationToken).ConfigureAwait(false);
        if (!composed.Success || composed.Data is null)
            return ApiResponse<ResolvedProfile>.Fail(
                composed.Error ?? "profile.resolve.failed: composition failed.",
                kind: composed.ErrorKind);

        byte[] canonical = CanonicalProfileJson.Serialize(composed.Data);
        string sha256 = Convert.ToHexString(SHA256.HashData(canonical)).ToLowerInvariant();

        Profile? profile;
        try
        {
            profile = JsonSerializer.Deserialize(canonical, ProfileJsonContext.Default.Profile);
        }
        catch (JsonException ex)
        {
            return ApiResponse<ResolvedProfile>.Fail(
                $"profile.resolved.deserialize: {ex.Message}",
                kind: ApiErrorKind.InvalidArgument,
                exception: ex);
        }
        if (profile is null)
            return ApiResponse<ResolvedProfile>.Fail(
                "profile.resolved.null: canonical JSON deserialised to null.",
                kind: ApiErrorKind.InvalidArgument);

        ApiResponse<Profile> validated = store.Validate(profile, operationSettings);
        if (!validated.Success)
            return ApiResponse<ResolvedProfile>.Fail(
                validated.Error ?? "profile.resolved.invalid: resolved profile failed validation.",
                kind: validated.ErrorKind);

        // T13b-3 validation order: profile validates against GLOBAL settings
        // (above), THEN its own settings block applies to produce the effective
        // settings downstream runs see. No circularity.
        ApiResponse<ResearchSettings> effective = ProfileSettingsApplier.ApplyTightenOnly(profile.Settings, operationSettings);
        if (!effective.Success || effective.Data is null)
            return ApiResponse<ResolvedProfile>.Fail(effective.Error!, kind: effective.ErrorKind);

        return ApiResponse<ResolvedProfile>.Ok(new ResolvedProfile(profile, sha256, chain, effective.Data));
    }

    private async Task<ApiResponse<JsonObject>> ComposeAsync(
        string id,
        HashSet<string> visited,
        List<string> chain,
        int depth,
        ResearchSettings operationSettings,
        CancellationToken cancellationToken)
    {
        int maxDepth = operationSettings.Limits.ExtendsChainMaxDepth;
        if (depth > maxDepth)
            return ApiResponse<JsonObject>.Fail(
                $"profile.extends.tooDeep: extends chain exceeds max depth of {maxDepth} (last id: '{id}').",
                kind: ApiErrorKind.InvalidArgument);

        if (!visited.Add(id))
            return ApiResponse<JsonObject>.Fail(
                $"profile.extends.cycle: profile id '{id}' appears twice in the extends chain.",
                kind: ApiErrorKind.InvalidArgument);

        ApiResponse<JsonObject> loaded = await store.LoadRawAsync(id, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success || loaded.Data is null)
            return loaded;

        JsonObject current = loaded.Data;
        string? parentId = current["extends"]?.GetValue<string>();

        if (parentId is null)
        {
            chain.Insert(0, id);
            current.Remove("extends");
            return ApiResponse<JsonObject>.Ok(current);
        }

        ApiResponse<JsonObject> parent = await ComposeAsync(parentId, visited, chain, depth + 1, operationSettings, cancellationToken).ConfigureAwait(false);
        if (!parent.Success || parent.Data is null)
            return parent;

        chain.Add(id);
        current.Remove("extends");
        return ApiResponse<JsonObject>.Ok(DeepMergeObject(parent.Data, current));
    }

    internal static JsonObject DeepMergeObject(JsonObject parent, JsonObject child)
    {
        HashSet<string> keys = new(StringComparer.Ordinal);
        foreach (KeyValuePair<string, JsonNode?> p in parent) keys.Add(p.Key);
        foreach (KeyValuePair<string, JsonNode?> c in child) keys.Add(c.Key);

        JsonObject result = [];
        foreach (string key in keys)
        {
            bool inChild = child.ContainsKey(key);
            bool inParent = parent.ContainsKey(key);
            JsonNode? parentVal = inParent ? parent[key] : null;
            JsonNode? childVal = inChild ? child[key] : null;

            if (!inChild)
            {
                result[key] = parentVal?.DeepClone();
                continue;
            }
            if (childVal is null)
            {
                // Explicit null in child: drop the key.
                continue;
            }
            if (!inParent || parentVal is null)
            {
                result[key] = childVal.DeepClone();
                continue;
            }
            if (parentVal is JsonObject po && childVal is JsonObject co)
            {
                result[key] = DeepMergeObject(po, co);
                continue;
            }
            if (parentVal is JsonArray pa && childVal is JsonArray ca)
            {
                result[key] = MergeArray(pa, ca);
                continue;
            }
            result[key] = childVal.DeepClone();
        }
        return result;
    }

    internal static JsonArray MergeArray(JsonArray parent, JsonArray child)
    {
        bool replace = false;
        foreach (JsonNode? item in child)
        {
            if (item is JsonObject obj
                && obj["replace"] is JsonValue flagNode
                && flagNode.TryGetValue(out bool flag)
                && flag)
            {
                replace = true;
                break;
            }
        }

        JsonArray merged = [];
        if (!replace)
        {
            foreach (JsonNode? item in parent)
                merged.Add(item?.DeepClone());
        }
        foreach (JsonNode? item in child)
        {
            if (item is JsonObject obj && obj.ContainsKey("replace"))
            {
                JsonObject clone = (JsonObject)obj.DeepClone();
                clone.Remove("replace");
                if (clone.Count == 0) continue; // marker-only element — consumed, not emitted
                merged.Add(clone);
            }
            else
            {
                merged.Add(item?.DeepClone());
            }
        }
        return merged;
    }
}
