namespace ExHyperV.Research;

/// <summary>
/// Runtime inputs for a preflight run — things the profile does not and should
/// not pin (the researcher-supplied VHDX path is a per-machine concern; the
/// profile only records the image's <c>id/version/sha256</c>).
/// </summary>
/// <param name="BaseImagePath">
/// Absolute path to the researcher-supplied base VHDX. T06's lab-create wires
/// this into <c>VmCreationParameters.VhdPath</c> with <c>DiskMode=1</c> and
/// <c>CreateDifferencingDisk=true</c>, so the base image is kept read-only and
/// the lab writes to a differencing child under
/// <see cref="PathConfig.Workspaces"/>.
/// </param>
/// <param name="Host">Host capability snapshot, see <see cref="HostCapabilities"/>.</param>
public sealed record PreflightContext(
    string BaseImagePath,
    HostCapabilities Host);
