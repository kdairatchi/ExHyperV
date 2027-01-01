using System;

namespace ExHyperV.Research;

/// <summary>
/// A disposable lab environment: one Hyper-V VM backed by a differencing
/// disk whose parent is the researcher-supplied base VHDX.
/// </summary>
/// <remarks>
/// <para>
/// The lab is the long-lived environment; a <see cref="Run"/> is one attempt
/// against it. One lab can host many runs — snapshot-and-restore between
/// runs lands in ticket 14.
/// </para>
/// <para>
/// Persisted at
/// <c>&lt;Paths.Workspaces&gt;/&lt;LabId&gt;/lab.json</c>; the differencing
/// disk at <c>&lt;Paths.Workspaces&gt;/&lt;LabId&gt;/lab.vhdx</c>.
/// </para>
/// </remarks>
/// <param name="LabId">UUIDv7 identifier.</param>
/// <param name="DisplayName">Optional free-form label; not used for routing.</param>
/// <param name="ProfileId">Profile the lab was planned from.</param>
/// <param name="ResolvedProfileSha256">Canonical hash of the resolved profile.</param>
/// <param name="BaseImagePath">
/// Researcher-supplied parent VHDX, persisted in its <c>Path.GetFullPath</c>
/// canonical form. Plan canonicalises once and every downstream step
/// (Create's approved-root revalidation, preflight read, header+size
/// hashing, backend provisioning) consumes this exact persisted value.
/// A manifest whose <c>BaseImagePath</c> is not byte-identical to its
/// own <c>Path.GetFullPath</c> is rejected at Create with
/// <c>lab.baseImagePath.notCanonical</c>, which the researcher recovers
/// by re-planning. See <see cref="BaseImageBoundHash"/> for the bounded
/// identity binding and its explicit limitations.
/// </param>
/// <param name="DifferencingDiskPath">Per-lab child VHDX; writes land here.</param>
/// <param name="VmName">Hyper-V VM name assigned at plan time.</param>
/// <param name="Vcpu">vCPU count captured from the resolved profile at plan time.</param>
/// <param name="MemoryMiB">Memory in MiB captured from the resolved profile at plan time.</param>
/// <param name="IsolationMode">
/// Isolation mode captured from the resolved profile at plan time — the
/// authoritative source for the fail-closed networked check. A profile-id
/// suffix match would miss a custom overlay with an arbitrary id and
/// <c>isolation.mode: "networked"</c>, which is exactly the case the
/// scope invariant exists to cover.
/// </param>
/// <param name="SwitchId">
/// Virtual switch id for networked labs. v0.1 never populates this — networked
/// profiles are refused at <c>CreateAsync</c> until the scope-record ticket lands
/// (fail-closed on the <c>require scope before enabling networked</c> invariant).
/// </param>
/// <param name="State">Current lifecycle state.</param>
/// <param name="StateReason">
/// Free-form reason for the current state. Populated for <see cref="LabState.Errored"/>
/// and <see cref="LabState.Destroyed"/>; null otherwise.
/// </param>
/// <param name="CreatedAtUtc">When the plan was recorded.</param>
/// <param name="LastTransitionAtUtc">When the lab last moved between states.</param>
/// <param name="RestoredFromCheckpointId">
/// Provenance of the last successful checkpoint restore, or null if the lab has
/// not been restored. Readers persist this so run manifests can state
/// "reproduction performed after restore to checkpoint X".
/// </param>
/// <param name="Resources">Physical resource identities captured during provisioning.</param>
/// <param name="DiskGiB">Disk requirement pinned at planning time for host preflight.</param>
public sealed record Lab(
    string LabId,
    string? DisplayName,
    string ProfileId,
    string ResolvedProfileSha256,
    string BaseImagePath,
    string DifferencingDiskPath,
    string VmName,
    int Vcpu,
    int MemoryMiB,
    string IsolationMode,
    string? SwitchId,
    LabState State,
    string? StateReason,
    DateTime CreatedAtUtc,
    DateTime LastTransitionAtUtc,
    Guid? RestoredFromCheckpointId = null,
    LabResourceBinding? Resources = null,
    int? DiskGiB = null)
{
    /// <summary>
    /// R-05 plan-time binding: SHA-256 of the base image's first
    /// <c>64 KiB</c> + the file size as 8-byte little-endian bytes,
    /// captured at <see cref="IResearchLabService.PlanAsync"/> and
    /// re-verified at <see cref="IResearchLabService.CreateAsync"/>.
    /// A manifest without this value is refused at Create with
    /// <c>lab.baseImage.boundHash.required</c>; recovery is re-plan.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The value is a <em>bounded</em> header+size fingerprint, NOT a
    /// full-file hash and NOT a race-proof integrity guarantee. It
    /// catches whole-parent-swap between Plan and Create at O(KB) cost;
    /// it does not protect against in-place edits past the first 64 KiB
    /// that preserve the file's size, nor against a concurrent writer
    /// that alters bytes after the Create-time hash measurement but
    /// before the backend opens the parent. The init-only setter with
    /// a nullable type is a serialisation affordance for backward
    /// compatibility of the <em>wire format</em>; it does NOT sanction
    /// a null persisted value (see the refusal above).
    /// </para>
    /// </remarks>
    public string? BaseImageBoundHash { get; init; }
}

/// <summary>The created Hyper-V VM GUID and the differencing disk's host file identity.</summary>
public sealed record LabResourceBinding(Guid VmId, string DiskIdentity);
