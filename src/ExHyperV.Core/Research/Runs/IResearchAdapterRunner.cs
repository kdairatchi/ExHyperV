using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// Orchestrates adapter execution for a research run. Drives
/// <see cref="IResearchRunService"/> step records and invokes adapters
/// resolved from <see cref="IToolAdapterRegistry"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Scope:</b> runs a planned run to completion or error. Does not plan
/// the run (<see cref="IResearchRunService.PlanAsync"/>), does not write
/// the evidence bundle (T09b's <c>IResearchEvidenceBundleWriter</c>),
/// does not orchestrate the lab (<c>provision</c>/<c>reset</c> steps are
/// recorded <see cref="RunStepState.Skipped"/> — see v1 note below).
/// </para>
/// <para>
/// <b>Step type mapping (v1):</b>
/// </para>
/// <list type="bullet">
/// <item><c>preflight</c> → <see cref="IToolAdapter.PreflightAsync"/></item>
/// <item><c>run</c> → <see cref="IToolAdapter.RunAsync"/></item>
/// <item><c>collect</c> → <see cref="IToolAdapter.CollectAsync"/></item>
/// <item><c>sanitize</c> → <see cref="IToolAdapter.SanitizeAsync"/></item>
/// <item><c>manual</c> → recorded <c>Succeeded</c> with note (T12 wires manual handoff)</item>
/// <item><c>provision</c>, <c>reset</c> → recorded <c>Skipped</c> (lab-level, not runner-driven)</item>
/// </list>
/// <para>
/// <b>Adapter fan-out:</b> a step with <see cref="ProfileStep.Adapter"/>
/// set invokes only that adapter. A step with <c>Adapter == null</c> for
/// one of the adapter-mapped types invokes every <see cref="ProfileTool"/>
/// in declaration order.
/// </para>
/// <para>
/// <b>Failure semantics:</b> a step fails if any adapter errored in that
/// step. On step failure, subsequent adapter-mapped steps are recorded
/// <see cref="RunStepState.Skipped"/>; <see cref="IToolAdapter.CleanupAsync"/>
/// still runs for every adapter touched (so no half-state leaks); the run
/// finishes as <see cref="RunState.Errored"/>.
/// </para>
/// </remarks>
public interface IResearchAdapterRunner
{
    /// <summary>
    /// Execute every step of the already-planned run under
    /// <paramref name="runId"/>. The run must be in
    /// <see cref="RunState.Running"/> after a successful
    /// <see cref="IResearchRunService.StartAsync"/>. The runner creates
    /// per-adapter staging directories under
    /// <paramref name="bundleRoot"/><c>/artifacts/&lt;adapterId&gt;/</c>;
    /// T09b's bundle writer finalises the directory.
    /// </summary>
    Task<ApiResponse<ResearchRunCompletion>> ExecuteAsync(
        string runId,
        ResolvedProfile profile,
        AdapterInput primaryInput,
        string bundleRoot,
        CancellationToken cancellationToken);
}
