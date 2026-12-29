using System.Collections.Generic;

namespace ExHyperV.Research;

/// <summary>Aggregate of every <see cref="PreflightCheck"/> a single probe run produced.</summary>
/// <param name="Checks">Every probe outcome, in run order.</param>
public sealed record PreflightResult(IReadOnlyList<PreflightCheck> Checks)
{
    /// <summary>
    /// True if any check is <see cref="ValidationSeverity.Error"/>. The run
    /// lifecycle service gates <c>Start</c> on this: a blocking preflight
    /// error must be resolved before a run goes <c>Planned → Running</c>.
    /// </summary>
    public bool HasBlockingErrors
    {
        get
        {
            foreach (PreflightCheck c in Checks)
                if (c.Severity == ValidationSeverity.Error) return true;
            return false;
        }
    }
}
