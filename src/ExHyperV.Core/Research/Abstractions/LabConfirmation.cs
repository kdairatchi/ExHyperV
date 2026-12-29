using System;

namespace ExHyperV.Research;

/// <summary>
/// Researcher acknowledgement required for a lab-level operation.
/// </summary>
/// <remarks>
/// Mirrors <see cref="RunConfirmation"/> deliberately — same shape, so future
/// work can unify both into a single <c>Confirmation</c> abstraction without
/// reshaping callers. T13b will add optional severity and policy-snapshot
/// fields; a <c>LabConfirmation</c> and a <c>RunConfirmation</c> grow in
/// parallel.
/// <para>
/// v0.1 uses this for <c>DestroyAsync</c>: the researcher must supply a
/// <c>destroy</c>-keyed confirmation before the differencing disk and
/// workspace are removed. Creation does not need one (an offline VM with no
/// writes to the base image is low-risk); destruction does, because
/// irreversible.
/// </para>
/// </remarks>
/// <param name="Key">The operation key, e.g. <c>destroy</c>.</param>
/// <param name="AcknowledgedAtUtc">When the researcher acknowledged.</param>
/// <param name="AcknowledgedBy">Optional identity; v0.1 does not authenticate.</param>
public sealed record LabConfirmation(
    string Key,
    DateTime AcknowledgedAtUtc,
    string? AcknowledgedBy = null);
