using System.Collections.Generic;

namespace ExHyperV.Research;

/// <summary>
/// Input to an <see cref="IToolAdapter"/>. The target path is the subject
/// file or directory; options carry adapter-specific key/value pairs.
/// </summary>
/// <param name="TargetPath">Absolute path to the subject file or directory.</param>
/// <param name="Options">Adapter-specific key/value pairs. Empty for v1.</param>
public sealed record AdapterInput(
    string TargetPath,
    IReadOnlyDictionary<string, string> Options);
