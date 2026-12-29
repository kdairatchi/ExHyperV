using System;

namespace ExHyperV.Research;

/// <summary>
/// A researcher's acknowledgement of something that must be confirmed before
/// a run starts — either a profile-declared confirmation (e.g. <c>start</c>,
/// <c>destroy</c>, <c>network</c>) or a validation warning snapshot on the
/// run.
/// </summary>
/// <remarks>
/// <para>
/// Shape grew additively in T13b: <see cref="Severity"/> and <see cref="Reason"/>
/// are optional, so older manifests (which never wrote them) keep loading.
/// </para>
/// <para>
/// A profile confirmation leaves <see cref="Severity"/> null and typically
/// <see cref="Reason"/> too. A warning ack sets
/// <see cref="Severity"/> = <see cref="ValidationSeverity.Warning"/> and
/// <see cref="Key"/> to the finding code; <see cref="Reason"/> carries the
/// researcher's rationale for proceeding.
/// </para>
/// </remarks>
/// <param name="Key">
/// The confirmation key. For a profile confirmation, this matches an entry
/// in the profile's <c>confirmations[]</c>. For a warning ack, this is the
/// validation-finding code (e.g. <c>profile.resources.memory.tight</c>).
/// </param>
/// <param name="AcknowledgedAtUtc">When the researcher acknowledged.</param>
/// <param name="AcknowledgedBy">
/// Optional identity the researcher chose to attribute the ack to. Not
/// required; v0.1 does not have authenticated users.
/// </param>
/// <param name="Severity">
/// Null for a profile confirmation. For a warning ack, this is the severity
/// of the finding being ack'd (currently always <see cref="ValidationSeverity.Warning"/>
/// — other severities do not need acks).
/// </param>
/// <param name="Reason">
/// Researcher-supplied rationale for the ack. Required when ack'ing a
/// warning so the audit trail answers "why did they proceed anyway?";
/// optional for profile confirmations.
/// </param>
public sealed record RunConfirmation(
    string Key,
    DateTime AcknowledgedAtUtc,
    string? AcknowledgedBy = null,
    ValidationSeverity? Severity = null,
    string? Reason = null);
