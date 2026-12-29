using System;
using System.Collections.Generic;

namespace ExHyperV.Research;

/// <summary>
/// Summary of an executed research run. Produced by
/// <see cref="IResearchAdapterRunner.ExecuteAsync"/>. Consumed by T09b's
/// bundle writer to persist <c>evidence-manifest.json</c> and
/// <c>redaction.json</c>.
/// </summary>
/// <param name="RunId">Run identifier passed into the runner.</param>
/// <param name="FinalState">
/// Terminal run state. <see cref="RunState.Completed"/> when every step
/// succeeded (or recorded a warning), <see cref="RunState.Errored"/>
/// otherwise.
/// </param>
/// <param name="AdapterRecords">
/// Per-adapter detail: metadata snapshot, per-phase outputs, per-phase
/// error codes. Aggregated across every step the adapter participated in.
/// </param>
public sealed record ResearchRunCompletion(
    string RunId,
    RunState FinalState,
    IReadOnlyList<AdapterRunRecord> AdapterRecords);

/// <summary>
/// Per-adapter record for an executed run. One entry per adapter that
/// participated in any step, regardless of outcome.
/// </summary>
/// <param name="AdapterId">Adapter id (matches <see cref="ToolMetadata.Id"/>).</param>
/// <param name="Metadata">Adapter metadata captured at run time.</param>
/// <param name="PhaseRecords">
/// One entry per phase the runner invoked on this adapter (preflight, run,
/// collect, sanitize, cleanup). Cleanup is always present; other phases
/// are present only if the profile declared a matching step.
/// </param>
public sealed record AdapterRunRecord(
    string AdapterId,
    ToolMetadata Metadata,
    IReadOnlyList<AdapterPhaseRecord> PhaseRecords);

/// <summary>
/// Per-phase outcome of one adapter invocation. The phase name is the
/// step type (preflight/run/collect/sanitize) or the literal
/// <c>"cleanup"</c> for the implicit cleanup pass.
/// </summary>
/// <param name="Phase">Phase name — <c>preflight</c>, <c>run</c>, <c>collect</c>, <c>sanitize</c>, <c>cleanup</c>.</param>
/// <param name="StepId">
/// The <see cref="ProfileStep.Id"/> that drove this invocation. Null for
/// the implicit cleanup pass.
/// </param>
/// <param name="Succeeded">True when the adapter returned success.</param>
/// <param name="Output">
/// The adapter's output when the phase returned one. Null for cleanup and
/// for phases that failed.
/// </param>
/// <param name="ErrorCode">Dotted error code when the phase failed; null otherwise.</param>
/// <param name="ErrorMessage">Human-readable error when the phase failed; null otherwise.</param>
public sealed record AdapterPhaseRecord(
    string Phase,
    string? StepId,
    bool Succeeded,
    AdapterOutput? Output,
    string? ErrorCode,
    string? ErrorMessage);
