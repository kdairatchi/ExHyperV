namespace ExHyperV.Research;

/// <summary>
/// Lifecycle state of a <see cref="Run"/>.
/// </summary>
/// <remarks>
/// Legal transitions (v0.1 — no Paused; defer to a follow-up when needed):
/// <list type="bullet">
/// <item><c>Planned → Running</c> via <c>StartAsync</c> (all required confirmations present).</item>
/// <item><c>Planned → Cancelled</c> via <c>CancelAsync</c> (never started).</item>
/// <item><c>Running → Completed</c> via <c>CompleteAsync</c>.</item>
/// <item><c>Running → Cancelled</c> via <c>CancelAsync</c>.</item>
/// <item><c>Running → Errored</c> via <c>ErrorAsync</c>.</item>
/// </list>
/// Terminal states (<c>Completed</c>, <c>Cancelled</c>, <c>Errored</c>) accept
/// no further transitions.
/// </remarks>
public enum RunState
{
    /// <summary>Created, not yet started. Confirmations are being gathered.</summary>
    Planned,
    /// <summary>Started; a step is executing.</summary>
    Running,
    /// <summary>All steps finished (some may have failed, see per-step outcomes).</summary>
    Completed,
    /// <summary>The researcher cancelled before completion.</summary>
    Cancelled,
    /// <summary>An unrecoverable error stopped the run.</summary>
    Errored,
}
