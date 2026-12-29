using System.Collections.Generic;

namespace ExHyperV.Research;

/// <summary>
/// Static descriptor for an <see cref="IToolAdapter"/>. Minimal MVP — the
/// full tool-matrix fields (fit score, install method, dependencies,
/// JSON-output flag) are deferred to a later ticket.
/// </summary>
/// <param name="Id">
/// Stable identifier. Matches <c>Profile.Tools[].Adapter</c>. Example:
/// <c>hash-metadata</c>.
/// </param>
/// <param name="DisplayName">Human-readable name shown in UI/logs.</param>
/// <param name="Version">
/// Pinned version string. For built-in adapters this tracks the lab
/// product version; for wrapped third-party tools, the wrapped binary's
/// version.
/// </param>
/// <param name="Side">
/// Where the adapter runs: <c>host</c>, <c>guest</c>, or <c>manual</c>
/// (researcher performs the step out-of-band).
/// </param>
/// <param name="License">
/// SPDX-style license identifier for a wrapped third-party tool.
/// <c>null</c> for built-in adapters with no third-party code.
/// </param>
/// <param name="Verification">
/// How a wrapped binary's identity is verified. <c>null</c> for built-in
/// adapters that have no external binary.
/// </param>
/// <param name="Capabilities">
/// Short, lower-case capability tags (e.g. <c>sha256</c>, <c>pe-metadata</c>).
/// Used for discovery, not enforcement.
/// </param>
public sealed record ToolMetadata(
    string Id,
    string DisplayName,
    string Version,
    string Side,
    string? License,
    ToolVerification? Verification,
    IReadOnlyList<string> Capabilities);

/// <summary>
/// How a wrapped third-party binary's identity is verified before use.
/// </summary>
/// <param name="Method">
/// <c>sha256</c> | <c>authenticode</c> | <c>sigstore</c>. One value per
/// adapter; adapters that need belt-and-braces verification should wrap
/// a single higher-trust method, not combine two.
/// </param>
/// <param name="ExpectedValue">
/// For <c>sha256</c>, 64-char lowercase hex of the pinned binary. For
/// <c>authenticode</c>, the expected subject name. For <c>sigstore</c>,
/// the expected certificate identity.
/// </param>
public sealed record ToolVerification(
    string Method,
    string ExpectedValue);
