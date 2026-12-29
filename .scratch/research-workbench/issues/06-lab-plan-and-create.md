# 06 — LabPlan and LabService.CreateAsync (T5)

Status: ready-for-agent
Type: task
Slice: 1b
Original ID: T5
Blocked by: 01, 02, 04
Size: M

## Outcome

Given a `ResolvedProfile` + a researcher-supplied `baseImage.path`, produce
a `LabPlan` snapshot (VM name, memory/cpu/disk sizing, network choice,
isolation flags, step order, tool side manifest) and then
`CreateAsync(plan, confirmationToken, ct)` to materialize the VM via
`VmCreateService`. Preflight must have been run (`PreflightReport.Status
== Passed`) and attached to the `CreateContext`; `CreateAsync` rejects if
the attached report is stale or missing.

## Files to touch

New under `src/ExHyperV.Core/Research/Labs/`:

- `IResearchLabService.cs`
- `ResearchLabService.cs`
- `LabPlan.cs`
- `LabIsolationOverlay.cs` — translates profile `isolation`/`integration` into
  a configuration overlay for `VmCreateService`.
- `LabStatus.cs`

Compose from:

- `Management/VirtualMachines/Instances/Creation/VmCreateService`
- `Management/VirtualMachines/Instances/Creation/VmCreationParameters`
- `Management/VirtualMachines/Instances/Creation/VmCreationOptions`
- `Management/VirtualMachines/Configuration/*`
- `Management/VirtualMachines/Network/*`

Tests at `src/ExHyperV.Core.Tests/Research/Labs/`:

- `LabPlanTests.cs` — snapshot test: plan from fixture profile matches
  expected VM name, NIC count, isolation flags.
- `ResearchLabServiceTests.cs` — fakes for `VmCreateService`; verify unsafe
  config (`clipboard=true` on offline) is rejected before any VM call;
  verify stale preflight is rejected.

## Test expectations

- `Instances/Creation` calls never happen with `integration.clipboard=true`
  for `isolation.mode=offline` (schema already prevents this; test confirms
  the service does not strip-and-pass either).
- VM name pattern `research-<profile-id>-<shortRunId>` enforced.
- Plan is immutable; `CreateAsync` hashes it and that hash becomes the
  confirmation token for `start` (same hash → same token).

## Resolved: researcher VHDX wiring

Verified in `src/ExHyperV.Core/Management/VirtualMachines/Instances/Creation/VmCreationParameters.cs`
before T1 greenlight. Lab creation uses an existing-disk + differencing
pattern, no workspace staging required:

```
params.DiskMode              = 1;                              // existing disk
params.VhdPath               = resolvedProfile.BaseImage.Path; // researcher-supplied
params.CreateDifferencingDisk = true;                          // baseline stays read-only
params.DifferencingDiskRoot  = labs/<labId>/                   // lab-owned child .vhdx lives here
params.IsoPath               = "";                             // never mount the sample as media
params.SwitchId              = isolation.Mode switch           // offline => null
{
    "offline"   => null,
    "private"   => researchInternalSwitchId,                   // create-if-missing
    "networked" => scopeRecord.SwitchId,
    _           => null
};
params.MemoryMiB             = resolvedProfile.Resources.MemoryMiB;
params.ProcessorCount        = resolvedProfile.Resources.Vcpu;
params.DiskSizeGiB           = resolvedProfile.Resources.DiskGiB; // ignored in DiskMode=1 unless base is grown
params.IsolationType         = "Disabled";                     // VM hardware isolation, not our mode
params.EnableSecureBoot      = true;
params.EnableTpm             = true;
```

The researcher's baseline VHDX is never written to by any lab. Multiple
labs share one baseline cleanly.

## Notes

- Isolation overlay must set virtual switch to a dedicated `research-offline`
  internal-only switch (create-if-missing). Networked mode uses the switch
  recorded on the scope record.
- Unit parity: `profile.resources.memoryMiB` → `params.MemoryMiB`;
  `profile.resources.diskGiB` → `params.DiskSizeGiB`. Never translate; the
  schema uses MiB/GiB on purpose.
- `IsolationType` in `VmCreationParameters` is **VM hardware isolation**
  (Disabled/VBS/SNP/TDX/RME/OpenHCL). Our `profile.isolation.mode` is
  **networking isolation** (offline/private/networked). Different concept.
  A future effort may expose VM-hardware isolation as a separate field.
