namespace ExHyperV.Research;

/// <summary>Lifecycle state of a <see cref="Lab"/>.</summary>
/// <remarks>
/// Transitions (v0.1):
/// <list type="bullet">
/// <item><c>Planning → Provisioned</c> via <c>CreateAsync</c>.</item>
/// <item><c>Planning → Errored</c> via <c>CreateAsync</c> when provisioning fails
/// (partial cleanup already run).</item>
/// <item><c>Provisioned → Running</c> via <c>StartAsync</c>.</item>
/// <item><c>Running → Stopped</c> via <c>StopAsync</c>.</item>
/// <item><c>Stopped → Running</c> via <c>StartAsync</c>.</item>
/// <item>Any non-terminal state <c>→ Destroyed</c> via <c>DestroyAsync</c>
/// with a <c>destroy</c> <see cref="LabConfirmation"/>.</item>
/// </list>
/// <c>Starting</c> is deliberately absent — provisioning lands in
/// <see cref="Provisioned"/> (VM exists, off) and start is a direct
/// transition. A transient "Starting" carries no observable state.
/// </remarks>
public enum LabState
{
    /// <summary>Record created; VM not yet provisioned.</summary>
    Planning,
    /// <summary>VM and differencing disk exist, VM is off.</summary>
    Provisioned,
    /// <summary>VM is running.</summary>
    Running,
    /// <summary>VM exists but is stopped (post-provision).</summary>
    Stopped,
    /// <summary>Provisioning failed partway; any partial resources have been cleaned up.</summary>
    Errored,
    /// <summary>VM and workspace have been removed. Terminal.</summary>
    Destroyed,
}
