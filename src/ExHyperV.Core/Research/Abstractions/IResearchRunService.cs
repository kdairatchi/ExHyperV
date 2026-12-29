using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// Owns the lifecycle of a <see cref="Run"/>: plan, confirm, start, record
/// step outcomes, and transition to a terminal state. Persists each change
/// to <c>&lt;Paths.Evidence&gt;/&lt;runId&gt;/run.json</c>.
/// </summary>
/// <remarks>
/// <para>
/// v0.1 is single-writer. A follow-up adds file locking when concurrent
/// callers become a risk (e.g. CLI + UI on the same workspace).
/// </para>
/// <para>
/// The service does not execute profile steps. Step execution is T07/T08's
/// job; this service records what those tickets observe via
/// <see cref="RecordStepAsync"/>.
/// </para>
/// </remarks>
public interface IResearchRunService
{
    /// <summary>
    /// Create a new <see cref="RunState.Planned"/> run and persist its
    /// manifest. <paramref name="findings"/> snapshots the validator's output
    /// on the run — see <see cref="Run.Findings"/>. If null, the run records
    /// no findings and <c>StartAsync</c> requires only profile confirmations.
    /// </summary>
    Task<ApiResponse<Run>> PlanAsync(ResolvedProfile resolved, string labId, IReadOnlyList<ProfileValidationFinding>? findings = null, CancellationToken cancellationToken = default);

    /// <summary>Load the manifest for an existing run.</summary>
    Task<ApiResponse<Run>> GetAsync(string runId, CancellationToken cancellationToken = default);

    /// <summary>List every runId that has a readable manifest under the configured evidence root.</summary>
    IReadOnlyList<string> ListRunIds();

    /// <summary>
    /// Record a researcher acknowledgement for a profile-declared confirmation
    /// key. Idempotent — a second call with the same key replaces the earlier
    /// timestamp rather than appending a duplicate. The resulting
    /// <see cref="RunConfirmation"/> has <see cref="RunConfirmation.Severity"/>
    /// set to null (profile-source ack).
    /// </summary>
    Task<ApiResponse<Run>> AddConfirmationAsync(string runId, string key, string? acknowledgedBy = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Record a researcher acknowledgement for a <see cref="ValidationSeverity.Warning"/>-
    /// severity finding. <paramref name="code"/> must match a finding in
    /// <see cref="Run.Findings"/> whose <see cref="ProfileValidationFinding.Severity"/>
    /// is <c>Warning</c>. <paramref name="reason"/> is required so the audit
    /// trail answers "why did they proceed?". Idempotent — a second call with
    /// the same <paramref name="code"/> replaces the earlier entry.
    /// </summary>
    Task<ApiResponse<Run>> AcknowledgeWarningAsync(string runId, string code, string reason, string? acknowledgedBy = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Transition <c>Planned → Running</c>. Fails if any profile confirmation
    /// or warning-severity finding ack is still missing.
    /// </summary>
    Task<ApiResponse<Run>> StartAsync(string runId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Record a step outcome. Replaces any existing entry for the same
    /// <see cref="RunStepOutcome.StepId"/>.
    /// </summary>
    Task<ApiResponse<Run>> RecordStepAsync(string runId, RunStepOutcome outcome, CancellationToken cancellationToken = default);

    /// <summary>Transition <c>Running → Completed</c>.</summary>
    Task<ApiResponse<Run>> CompleteAsync(string runId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Transition any non-terminal state to <c>Cancelled</c>. <paramref name="reason"/>
    /// is persisted as <see cref="Run.TerminalReason"/>.
    /// </summary>
    Task<ApiResponse<Run>> CancelAsync(string runId, string? reason = null, CancellationToken cancellationToken = default);

    /// <summary>
    /// Transition <c>Running → Errored</c> with a dotted code and human message.
    /// </summary>
    Task<ApiResponse<Run>> ErrorAsync(string runId, string errorCode, string errorMessage, CancellationToken cancellationToken = default);
}
