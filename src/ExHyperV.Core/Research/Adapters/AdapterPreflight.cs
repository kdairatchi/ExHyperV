using System.Collections.Generic;

namespace ExHyperV.Research;

/// <summary>
/// Readiness report from <see cref="IToolAdapter.PreflightAsync"/>. If
/// <see cref="Ready"/> is false, the runner must not call
/// <see cref="IToolAdapter.RunAsync"/>; the <see cref="Findings"/> explain
/// why, with severities.
/// </summary>
/// <param name="Ready">True when all findings are warnings or lower.</param>
/// <param name="Findings">Per-check results — code, message, severity.</param>
public sealed record AdapterPreflightResult(
    bool Ready,
    IReadOnlyList<AdapterPreflightFinding> Findings);

/// <summary>
/// One preflight check result. The code is a stable machine-readable
/// identifier; the message is a one-line human-readable description.
/// </summary>
/// <param name="Code">Stable code, e.g. <c>target.unreadable</c>.</param>
/// <param name="Message">One-line human-readable description.</param>
/// <param name="Severity">One of the four <see cref="ValidationSeverity"/> levels.</param>
public sealed record AdapterPreflightFinding(
    string Code,
    string Message,
    ValidationSeverity Severity);
