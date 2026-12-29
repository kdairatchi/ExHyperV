using System;

namespace ExHyperV.Research;

/// <summary>
/// What a Hyper-V checkpoint captured.
/// </summary>
/// <remarks>
/// <para><b>Standard</b>: VM config + memory state + disk state — fully suspendable restore.
/// Best for crash reproduction (resumes mid-crash). Default for research labs.</para>
/// <para><b>Production</b>: VM config + VSS-consistent disk state (no memory) — guest-aware,
/// filesystem-safe. Best for binary triage (restore to clean disk pre-detonation).</para>
/// </remarks>
public enum LabCheckpointKind
{
    /// <summary>VM config + memory + disk; suspendable.</summary>
    Standard,
    /// <summary>VM config + VSS-consistent disk; guest-aware.</summary>
    Production
}

/// <summary>
/// A Hyper-V checkpoint attached to a research lab's VM.
/// </summary>
/// <remarks>
/// Checkpoints are owned by Hyper-V, not by the lab manifest — the lab service
/// asks the backend to list them live; only <see cref="Lab.RestoredFromCheckpointId"/>
/// is persisted. The <see cref="Id"/> is Hyper-V's own <c>ConfigurationID</c>.
/// </remarks>
/// <param name="Id">Hyper-V <c>ConfigurationID</c> — stable across restore/delete operations.</param>
/// <param name="Name">Researcher-provided <c>ElementName</c>.</param>
/// <param name="CreatedAtUtc">When Hyper-V created the checkpoint.</param>
/// <param name="ParentId">Parent checkpoint id, or null if this is a root checkpoint.</param>
/// <param name="Kind">What was captured.</param>
public sealed record LabCheckpoint(
    Guid Id,
    string Name,
    DateTimeOffset CreatedAtUtc,
    Guid? ParentId,
    LabCheckpointKind Kind);

/// <summary>
/// Narrow backend-level checkpoint record, independent of the lab layer.
/// </summary>
/// <remarks>
/// Kept separate from <see cref="LabCheckpoint"/> so the backend interface
/// stays replaceable without dragging lab-domain types into the fake.
/// </remarks>
/// <param name="Id">Hyper-V <c>ConfigurationID</c>.</param>
/// <param name="Name">Checkpoint <c>ElementName</c>.</param>
/// <param name="CreatedAtUtc">Creation timestamp in UTC.</param>
/// <param name="ParentId">Parent checkpoint id, or null for a root.</param>
/// <param name="Kind">What the backend captured.</param>
public sealed record BackendCheckpoint(
    Guid Id,
    string Name,
    DateTimeOffset CreatedAtUtc,
    Guid? ParentId,
    LabCheckpointKind Kind);
