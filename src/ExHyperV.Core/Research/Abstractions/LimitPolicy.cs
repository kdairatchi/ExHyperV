namespace ExHyperV.Research;

/// <summary>
/// Configurable numeric bounds consumed by the validator and the resolver.
/// </summary>
/// <remarks>
/// Each bound has a shipped default (see <see cref="Default"/>). A researcher
/// who needs a larger memory ceiling or a deeper <c>extends</c> chain creates
/// a custom <see cref="LimitPolicy"/> (today in-memory, from JSON in T13b).
/// </remarks>
/// <param name="VcpuMin">Minimum allowed <c>resources.vcpu</c> value.</param>
/// <param name="VcpuMax">Maximum allowed <c>resources.vcpu</c> value.</param>
/// <param name="MemoryMiBMin">Minimum allowed <c>resources.memoryMiB</c>.</param>
/// <param name="MemoryMiBMax">Maximum allowed <c>resources.memoryMiB</c>.</param>
/// <param name="DiskGiBMin">Minimum allowed <c>resources.diskGiB</c>.</param>
/// <param name="DiskGiBMax">Maximum allowed <c>resources.diskGiB</c>.</param>
/// <param name="RetentionDaysMin">Minimum allowed <c>evidence.retentionDays</c>.</param>
/// <param name="RetentionDaysMax">Maximum allowed <c>evidence.retentionDays</c>.</param>
/// <param name="ExtendsChainMaxDepth">
/// Max number of parents the resolver will walk in an <c>extends</c> chain
/// before failing with <c>profile.extends.tooDeep</c>.
/// </param>
/// <param name="MaxCheckpointsPerLab">
/// Max number of Hyper-V checkpoints a single lab may hold. Enforced at the
/// lab-service layer before <c>CreateCheckpointAsync</c> reaches the backend;
/// depth is NOT bounded here — long merge chains are rejected indirectly by
/// bounding the total count. A dedicated depth cap can be added later if
/// merge times become a concern.
/// </param>
/// <param name="MaxAdapterInputBytes">
/// Max size in bytes of a file an <see cref="IToolAdapter"/> will accept as
/// its input. Enforced in both preflight and the run entry point (defence
/// in depth). Default 2 GiB keeps the hash cost bounded (~20 s on NVMe);
/// raise it only when the researcher deliberately hashes bigger artifacts.
/// </param>
public sealed record LimitPolicy(
    int VcpuMin,
    int VcpuMax,
    int MemoryMiBMin,
    int MemoryMiBMax,
    int DiskGiBMin,
    int DiskGiBMax,
    int RetentionDaysMin,
    int RetentionDaysMax,
    int ExtendsChainMaxDepth,
    int MaxCheckpointsPerLab,
    long MaxAdapterInputBytes)
{
    /// <summary>Shipped defaults — pinned to the values T1/T2 originally hardcoded.</summary>
    public static LimitPolicy Default { get; } = new(
        VcpuMin: 1,
        VcpuMax: 64,
        MemoryMiBMin: 512,
        MemoryMiBMax: 262144,
        DiskGiBMin: 10,
        DiskGiBMax: 4096,
        RetentionDaysMin: 1,
        RetentionDaysMax: 3650,
        ExtendsChainMaxDepth: 8,
        MaxCheckpointsPerLab: 8,
        MaxAdapterInputBytes: 2L * 1024L * 1024L * 1024L);
}
