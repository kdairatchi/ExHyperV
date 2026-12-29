using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// No-op adapter. Every phase succeeds with <see cref="AdapterOutput.Empty"/>.
/// Shipped profiles that are still building up their tool chain can declare
/// <c>"noop"</c> as a smoke-test placeholder; the runner then validates
/// end-to-end wiring without producing evidence.
/// </summary>
/// <remarks>
/// Registered in the production container alongside <see cref="HashMetadataAdapter"/>.
/// Keep it trivial — if a profile needs real behaviour, swap in a real adapter;
/// never extend this one.
/// </remarks>
public sealed class NoopAdapter : IToolAdapter
{
    /// <inheritdoc />
    public ToolMetadata Metadata { get; } = new(
        Id: "noop",
        DisplayName: "No-Op",
        Version: "1.0.0",
        Side: "host",
        License: null,
        Verification: null,
        Capabilities: ["noop"]);

    /// <inheritdoc />
    public Task<ApiResponse<AdapterPreflightResult>> PreflightAsync(AdapterInput input, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(ApiResponse<AdapterPreflightResult>.Ok(new AdapterPreflightResult(true, [])));
    }

    /// <inheritdoc />
    public Task<ApiResponse<AdapterOutput>> RunAsync(AdapterInput input, string runDir, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(ApiResponse<AdapterOutput>.Ok(AdapterOutput.Empty));
    }

    /// <inheritdoc />
    public Task<ApiResponse<AdapterOutput>> CollectAsync(AdapterOutput runOutput, string runDir, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(ApiResponse<AdapterOutput>.Ok(runOutput));
    }

    /// <inheritdoc />
    public Task<ApiResponse<AdapterOutput>> SanitizeAsync(AdapterOutput artifacts, string runDir, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(ApiResponse<AdapterOutput>.Ok(artifacts));
    }

    /// <inheritdoc />
    public Task<ApiResponse> CleanupAsync(string runDir, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(ApiResponse.Ok());
    }
}
