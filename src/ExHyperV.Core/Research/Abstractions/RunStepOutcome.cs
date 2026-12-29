using System;

namespace ExHyperV.Research;

/// <summary>Result of a single step within a <see cref="Run"/>.</summary>
/// <param name="StepId">The step id from the profile's <c>steps[]</c>.</param>
/// <param name="State">Current state of the step.</param>
/// <param name="StartedAtUtc">When the step started (null if still Pending).</param>
/// <param name="FinishedAtUtc">When the step finished (null if not finished).</param>
/// <param name="ErrorCode">
/// Dotted error code when the step failed. Null for non-Failed states.
/// </param>
/// <param name="ErrorMessage">Human-readable error message when the step failed.</param>
public sealed record RunStepOutcome(
    string StepId,
    RunStepState State,
    DateTime? StartedAtUtc = null,
    DateTime? FinishedAtUtc = null,
    string? ErrorCode = null,
    string? ErrorMessage = null);
