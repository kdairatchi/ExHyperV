using System;
using System.Collections.Generic;
using System.Linq;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <inheritdoc />
public sealed class ToolAdapterRegistry : IToolAdapterRegistry
{
    private readonly Dictionary<string, IToolAdapter> byId;
    private readonly IReadOnlyList<ToolMetadata> metadata;

    /// <summary>
    /// Build the registry from the given adapters. Fails fast if two
    /// adapters share a <see cref="ToolMetadata.Id"/>.
    /// </summary>
    public ToolAdapterRegistry(IEnumerable<IToolAdapter> adapters)
    {
        ArgumentNullException.ThrowIfNull(adapters);
        byId = new(StringComparer.Ordinal);
        List<ToolMetadata> ordered = [];
        foreach (IToolAdapter adapter in adapters)
        {
            string id = adapter.Metadata.Id;
            if (!byId.TryAdd(id, adapter))
                throw new ArgumentException(
                    $"registry.duplicate: adapter id '{id}' is registered by both '{byId[id].GetType().FullName}' and '{adapter.GetType().FullName}'.",
                    nameof(adapters));
            ordered.Add(adapter.Metadata);
        }
        metadata = ordered;
    }

    /// <inheritdoc />
    public ApiResponse<IToolAdapter> Resolve(string adapterId)
    {
        if (string.IsNullOrEmpty(adapterId))
            return ApiResponse<IToolAdapter>.Fail(
                "adapter.registry.id.required: adapter id must be non-empty.",
                kind: ApiErrorKind.InvalidArgument);
        return byId.TryGetValue(adapterId, out IToolAdapter? adapter)
            ? ApiResponse<IToolAdapter>.Ok(adapter)
            : ApiResponse<IToolAdapter>.Fail(
                $"adapter.registry.notFound: no adapter is registered with id '{adapterId}'. Known ids: [{string.Join(", ", byId.Keys.OrderBy(k => k, StringComparer.Ordinal))}].",
                kind: ApiErrorKind.NotFound);
    }

    /// <inheritdoc />
    public IReadOnlyList<ToolMetadata> ListMetadata() => metadata;
}
