using System;
using System.Collections.Generic;

namespace ExHyperV.Research;

/// <summary>
/// Configurable enum member sets consumed by the validator.
/// </summary>
/// <remarks>
/// Every string enum in a profile (os family, isolation mode, confirmation
/// token, step type, tool side) ships with a canonical set in
/// <see cref="Default"/>. A researcher who adds a new value (e.g. a custom
/// <c>run</c> variant like <c>probe</c>) overlays <see cref="AllowedValues"/>
/// without forking the validator.
/// </remarks>
/// <param name="OsFamily">Allowed values for <c>osFamily</c>.</param>
/// <param name="IsolationMode">Allowed values for <c>isolation.mode</c>.</param>
/// <param name="Confirmations">Allowed values for each <c>confirmations[]</c> entry.</param>
/// <param name="StepType">Allowed values for each <c>steps[].type</c>.</param>
/// <param name="ToolSide">Allowed values for each <c>tools[].side</c>.</param>
public sealed record AllowedValues(
    IReadOnlyList<string> OsFamily,
    IReadOnlyList<string> IsolationMode,
    IReadOnlyList<string> Confirmations,
    IReadOnlyList<string> StepType,
    IReadOnlyList<string> ToolSide)
{
    /// <summary>Shipped defaults — the five canonical member sets.</summary>
    public static AllowedValues Default { get; } = new(
        OsFamily: ["windows", "linux", "any"],
        IsolationMode: ["offline", "private", "networked"],
        Confirmations: ["start", "destroy", "network", "restore", "deleteCheckpoint"],
        StepType: ["preflight", "provision", "run", "collect", "sanitize", "reset", "manual"],
        ToolSide: ["host", "guest", "manual"]);

    /// <summary>Does <paramref name="value"/> appear in <see cref="OsFamily"/>?</summary>
    public bool AllowsOsFamily(string value) => Contains(OsFamily, value);

    /// <summary>Does <paramref name="value"/> appear in <see cref="IsolationMode"/>?</summary>
    public bool AllowsIsolationMode(string value) => Contains(IsolationMode, value);

    /// <summary>Does <paramref name="value"/> appear in <see cref="Confirmations"/>?</summary>
    public bool AllowsConfirmation(string value) => Contains(Confirmations, value);

    /// <summary>Does <paramref name="value"/> appear in <see cref="StepType"/>?</summary>
    public bool AllowsStepType(string value) => Contains(StepType, value);

    /// <summary>Does <paramref name="value"/> appear in <see cref="ToolSide"/>?</summary>
    public bool AllowsToolSide(string value) => Contains(ToolSide, value);

    private static bool Contains(IReadOnlyList<string> list, string value)
    {
        for (int i = 0; i < list.Count; i++)
            if (string.Equals(list[i], value, StringComparison.Ordinal)) return true;
        return false;
    }
}
