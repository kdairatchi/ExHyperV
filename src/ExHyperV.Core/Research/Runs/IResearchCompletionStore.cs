using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// Persistence seam for <see cref="ResearchRunCompletion"/>. An internal
/// collaborator of the runner (writes) and the evidence service (reads).
/// MCP tools do not consume this seam.
/// </summary>
/// <remarks>
/// A completion is the authoritative record of what adapters the runner
/// actually executed. Finalization reads the persisted completion; a
/// caller-supplied completion is never trusted. See <c>GLOSSARY.md</c>.
/// </remarks>
public interface IResearchCompletionStore
{
    /// <summary>
    /// Publish the first completion record for a run using a same-directory
    /// <c>*.writing</c> staging file. A published completion or committed
    /// evidence already present produces a conflict.
    /// </summary>
    Task<ApiResponse> SaveAsync(string runId, ResearchRunCompletion completion, CancellationToken cancellationToken = default);

    /// <summary>
    /// Load the completion record for a run. Returns
    /// <see cref="ApiErrorKind.NotFound"/> when no record has been saved.
    /// </summary>
    Task<ApiResponse<ResearchRunCompletion>> GetAsync(string runId, CancellationToken cancellationToken = default);
}
