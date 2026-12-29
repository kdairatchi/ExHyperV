using System;
using System.Collections.Generic;

namespace ExHyperV.Research;

/// <summary>
/// A disposable-lab run attached to a resolved profile.
/// Serialised to <c>&lt;Paths.Evidence&gt;/&lt;RunId&gt;/run.json</c>.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="RunId"/> is a UUIDv7 (<see cref="Guid.CreateVersion7()"/>), so
/// IDs sort by creation time and no external counter is needed.
/// </para>
/// <para>
/// <see cref="Confirmations"/> is deliberately an object array, not a flat
/// list of strings — see <see cref="RunConfirmation"/> for the shape.
/// </para>
/// <para>
/// T13b pinned <see cref="Findings"/> on the manifest: a snapshot of the
/// validation findings (all severities) at plan time. <c>StartAsync</c>
/// enforces that every <see cref="ValidationSeverity.Warning"/>-severity
/// finding has a matching ack before the run transitions.
/// </para>
/// </remarks>
/// <param name="RunId">UUIDv7 identifier for this run.</param>
/// <param name="ProfileId">The profile's declared <c>id</c>.</param>
/// <param name="ResolvedProfileSha256">
/// Canonical-JSON SHA-256 of the resolved profile — the reproducibility anchor.
/// </param>
/// <param name="LabId">The lab this run operates against (created in T06).</param>
/// <param name="CreatedAtUtc">When the run was planned.</param>
/// <param name="StartedAtUtc">When the run entered <see cref="RunState.Running"/>; null until then.</param>
/// <param name="FinishedAtUtc">When the run reached a terminal state; null until then.</param>
/// <param name="State">Current lifecycle state.</param>
/// <param name="TerminalReason">
/// Free-form description of why the run cancelled or errored. Null for
/// non-terminal states and for <see cref="RunState.Completed"/>.
/// </param>
/// <param name="RequiredConfirmations">
/// Snapshot of the profile's <c>confirmations[]</c> at plan time. StartAsync
/// refuses to transition until every key here has a matching
/// <see cref="RunConfirmation"/> in <see cref="Confirmations"/>.
/// </param>
/// <param name="Findings">
/// Snapshot of validation findings at plan time, across every severity.
/// <c>Warning</c>-severity entries require a matching ack before
/// <c>StartAsync</c>. <c>Preference</c> and <c>Skipped</c> entries are
/// recorded for the audit trail only.
/// </param>
/// <param name="Confirmations">Researcher acknowledgements gathered before start.</param>
/// <param name="Steps">Per-step outcomes in profile declaration order.</param>
/// <param name="EvidencePaths">
/// Relative paths (under <c>&lt;Paths.Evidence&gt;/&lt;RunId&gt;/</c>) of
/// collected artifacts. Empty until T07/T08 collect runs.
/// </param>
public sealed record Run(
    string RunId,
    string ProfileId,
    string ResolvedProfileSha256,
    string LabId,
    DateTime CreatedAtUtc,
    DateTime? StartedAtUtc,
    DateTime? FinishedAtUtc,
    RunState State,
    string? TerminalReason,
    IReadOnlyList<string> RequiredConfirmations,
    IReadOnlyList<ProfileValidationFinding> Findings,
    IReadOnlyList<RunConfirmation> Confirmations,
    IReadOnlyList<RunStepOutcome> Steps,
    IReadOnlyList<string> EvidencePaths);
