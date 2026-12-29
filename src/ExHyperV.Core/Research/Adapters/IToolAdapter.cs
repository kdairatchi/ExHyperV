using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// A pluggable tool that produces evidence for a research run. Six-phase
/// lifecycle: <see cref="PreflightAsync"/> → <see cref="RunAsync"/> →
/// <see cref="CollectAsync"/> → <see cref="SanitizeAsync"/> →
/// <see cref="CleanupAsync"/>. Metadata is a static descriptor.
/// </summary>
/// <remarks>
/// <para>
/// <b>Who calls this:</b> in v1 (T08), tests call the adapter directly. T09
/// will add an <c>IResearchAdapterRunner</c> that resolves an adapter from
/// <see cref="IToolAdapterRegistry"/> and runs the full lifecycle in order,
/// feeding the outputs into the evidence bundle writer.
/// </para>
/// <para>
/// <b>Write contract:</b> <see cref="RunAsync"/> is responsible for writing
/// its artifacts to disk, under <c>runDir</c>, at the paths it returns in
/// <see cref="AdapterOutput.Artifacts"/>. Byte arrays are never returned —
/// that forces the runner to invent buffering for large guest artifacts.
/// The "adapter writes, runner verifies" split keeps memory bounded.
/// </para>
/// <para>
/// <b>Preflight is advisory, not load-bearing.</b> Each phase re-validates
/// what it needs (defence in depth). A test that calls <see cref="RunAsync"/>
/// directly must still fail cleanly on a missing input or an oversize file.
/// </para>
/// </remarks>
public interface IToolAdapter
{
    /// <summary>Static descriptor — id, version, side, verification method.</summary>
    ToolMetadata Metadata { get; }

    /// <summary>
    /// Non-mutating readiness check. Reports whether this adapter can run on
    /// the given input and host without side effects.
    /// </summary>
    Task<ApiResponse<AdapterPreflightResult>> PreflightAsync(AdapterInput input, CancellationToken cancellationToken);

    /// <summary>
    /// Produce output artifacts. Writes files under <paramref name="runDir"/>
    /// at the paths returned in <see cref="AdapterOutput.Artifacts"/>.
    /// </summary>
    Task<ApiResponse<AdapterOutput>> RunAsync(AdapterInput input, string runDir, CancellationToken cancellationToken);

    /// <summary>
    /// Pull host-side or guest-side artifacts into <paramref name="runDir"/>.
    /// For a host-side adapter this is usually a pass-through over
    /// <paramref name="runOutput"/>. For a guest-side adapter this copies
    /// guest files to the host via integration services.
    /// </summary>
    Task<ApiResponse<AdapterOutput>> CollectAsync(AdapterOutput runOutput, string runDir, CancellationToken cancellationToken);

    /// <summary>
    /// Redact or transform collected artifacts. Writes sanitised copies
    /// alongside originals and records the diff in the output manifest.
    /// Return <paramref name="artifacts"/> unchanged if the adapter has
    /// nothing to redact.
    /// </summary>
    Task<ApiResponse<AdapterOutput>> SanitizeAsync(AdapterOutput artifacts, string runDir, CancellationToken cancellationToken);

    /// <summary>
    /// Leave the lab clean: terminate guest-side processes, remove temp
    /// files, flush handles. No-op for host-side adapters with no side
    /// effects.
    /// </summary>
    Task<ApiResponse> CleanupAsync(string runDir, CancellationToken cancellationToken);
}
