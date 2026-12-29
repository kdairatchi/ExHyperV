namespace ExHyperV.Research;

/// <summary>State of a single step within a <see cref="Run"/>.</summary>
public enum RunStepState
{
    /// <summary>Scheduled but not started.</summary>
    Pending,
    /// <summary>Currently executing.</summary>
    Running,
    /// <summary>Finished without error.</summary>
    Succeeded,
    /// <summary>Finished with an error (see <see cref="RunStepOutcome.ErrorCode"/>).</summary>
    Failed,
    /// <summary>Not executed because an earlier step failed or policy skipped it.</summary>
    Skipped,
}
