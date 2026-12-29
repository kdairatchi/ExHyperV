using System.Collections.Generic;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// Lookup for <see cref="IToolAdapter"/> instances by their stable
/// <see cref="ToolMetadata.Id"/>. The registry is built from the DI
/// container's registered adapters at startup.
/// </summary>
public interface IToolAdapterRegistry
{
    /// <summary>
    /// Resolve an adapter by its stable id. Returns
    /// <see cref="ApiErrorKind.NotFound"/> when no adapter claims the id.
    /// </summary>
    ApiResponse<IToolAdapter> Resolve(string adapterId);

    /// <summary>
    /// List the metadata of every registered adapter. Order is stable:
    /// insertion order from the DI container.
    /// </summary>
    IReadOnlyList<ToolMetadata> ListMetadata();
}
