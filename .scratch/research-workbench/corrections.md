# Verification Record — Research Workbench Design Paste

Captured 2026-12-29 (UTC). Paste was reviewed against the real repo tree
before any C# was written.

## What the paste got right

- Reuse the existing seams: `Management/Host.*`, `Management/VirtualMachines/Instances.*`,
  `Infrastructure/Diagnostics`, `Common/Results`. Do not fork a parallel VM stack.
- Taxonomy stays as separate linked references, not auto-mapped.
- Isolation defaults belong in schema `const`, not docs.
- Adapters never emit `ClaimType.Confirmed`.
- Slice split at the VM boundary.

## Corrections applied

### 1. ConsoleIpc path

- **Paste:** `Core/Backends/ConsoleIpc` OR `Business/ConsoleIpc`
- **Real:** `src/ExHyperV.Core/Business/Backends/ConsoleIpc/`
- **Namespace:** `ExHyperV.Core.Business.Backends.ConsoleIpc`

Files: `ConsoleIpcChannel`, `ConsoleIpcClient`, `ConsoleIpcCpuRing`,
`ConsoleIpcDiscovery`, `ConsoleIpcGpuDelivery`, `ConsoleIpcMemory`,
`ConsoleIpcSession.*` (partials), `ConsoleIpcTrust`, `ConsoleIpcWire`.

### 2. `Contracts/` is not where interfaces go

- **Paste:** "Core/Contracts/Research/ — add profile/adapter/evidence interfaces"
- **Real:** `ExHyperV.Core.csproj` has `<Compile Remove="Contracts\**" />`
  and `<EmbeddedResource Remove="Contracts\**" />`. Contents under
  `Contracts/Generator/*.cs` are a **documentation generator**
  (`Program.cs`, `ApiPresentation.cs`, `HostNavigation.cs`, `HtmlDocument.cs`,
  `UiSchemaExport.cs`, `WowSyncExport.cs`, etc.) with its own `Program.cs`.

**Decision:** interfaces go under `src/ExHyperV.Core/Research/Abstractions/`.
Recorded as ADR-002 in `decisions.md`.

### 3. MCP tool catalog is attribute-driven, not folder-driven

- **Paste:** "Mcp/Catalog — register research.* descriptors"
- **Real:** `Mcp/Catalog/` contains only `OsCatalogService.cs`. The MCP tool
  surface is flat files in `Mcp/Tools/*.cs`
  (`VmTools.cs`, `GuestFileTools.cs`, `OsCatalogTools.cs`, etc.) marked with
  `[McpServerToolType]` on the class and `[McpServerTool(Name = "...", ...)]`
  on each method. Many also carry `[CoreBinding(typeof(X), nameof(Y), ...)]`
  linking to the Core method. Registration is done by `Mcp/Hosting/ToolRegistry.cs`
  via attribute discovery.

**Decision:** new file `src/ExHyperV.Mcp/Tools/ResearchTools.cs`. Follow the
existing attribute pattern. Recorded as ADR-006.

## Facts the paste did not mention

### 4. No JSON-schema library

Only packages present: Core references `HvRDP`, `SharpZipLib`,
`System.Diagnostics.PerformanceCounter`, `Microsoft.NETFramework.ReferenceAssemblies.net48`.
Mcp references `ModelContextProtocol 2.3.0`,
`ModelContextProtocol.AspNetCore 2.3.0`,
`ModelContextProtocol.Extensions.Tasks 2.3.0`.

Core publishes with `PublishTrimmed=true; TrimMode=full` and
`JsonSerializerIsReflectionEnabledByDefault=false` under `SelfContained`.

**Decision:** profile validation is hand-written over `System.Text.Json`
typed records. `profile.schema.json` is documentation only. Recorded as ADR-003.

### 5. Target framework is `net11.0-windows`

Cutting edge. Any new dependency must support it. Current slice adds no new
dependencies.

### 6. Security surface is sparse

`src/ExHyperV.Core/Infrastructure/Security/` contains only
`TemporaryPrivileges.cs`. Redaction and hashing helpers are **new code** in
T7 and T9, not composition of existing helpers.

### 7. Diagnostics surface is rich

`Infrastructure/Diagnostics/` already has `LogRecord`, `LogRecord.Labels`,
`FlightRecorder`, `RollingLog`, `DiagnosticBundle`, `DiagnosticHost`,
`CrashHeader`, `FriendlyError`, `HostBaseline`, `KernelProperties`,
`LocalTraceListener`, `PciResources`, `VmTopology`, `VmcxManifest`,
`WindowsEvents`. T10 (run lifecycle) composes these for structured run logs.

### 8. `VmCreateService` surface

Files present: `VmCreateService.cs`, `VmCreateService.Options.cs`,
`VmCreationDirectory.cs`, `VmCreationOptions.cs`, `VmCreationParameters.cs`,
`VmCreationProgress.cs`, `VmCreationResult.cs`. T5 composes these; does not
re-query WMI directly.

### 9. Host preflight blocks

`Management/Host/HyperV/` has `HostAzureFeatureSetService`, `HostIommuProbe`,
`HyperVEnvironmentInspector`, `HyperVEnvironmentStatus`, `HyperVFeatureInstaller`,
`HyperVHostService`, `HyperVHostSettingsService`, `VmHostDefaultPaths`. T4
composes these; does not re-implement.

### 10. `InternalsVisibleTo` already covers our new code

Core grants internals to: `ExHyperV.CoreChecks`, `ExHyperV`, `ExHyperV.Server`,
`ExHyperV.Mcp`, `ExHyperV.Core.Tests`, `ExHyperV.Server.Tests`. `ExHyperV.App`
is intentionally excluded (matches AGENTS.md's `Backend/` boundary rule).
MCP handlers may reference research-service internals freely.

### 11. `VmCreationParameters` accepts a researcher VHDX directly

Added on second pass before T1 greenlight. T06 was flagged `needs-info`;
resolved by reading `VmCreationParameters.cs`.

- `DiskMode = 1` + `VhdPath = <researcher path>` passes the VHDX straight
  to `VmCreateService.DefineAtExactLocationAsync`.
- `CreateDifferencingDisk = true` on top of that keeps the baseline
  read-only. The lab writes to a differencing child under
  `DifferencingDiskRoot\<labName>\<labName>.vhdx`, which we set to the
  lab workspace path.
- `SwitchId = null` means "no NIC" — this is what `isolation.mode = offline`
  compiles down to.
- `IsoPath = ""` means no sample is mounted. We never pass the sample
  through this path.

T06 status flipped to `ready-for-agent`. No workspace-staging ticket needed.

### 12. `ApiResponse<T>` namespace is `ExHyperV.Tools`, not the file path

`src/ExHyperV.Core/Common/Results/ApiResponse.cs` declares
`namespace ExHyperV.Tools`. This is a repo convention: file location is
organisational, namespace is flat. Research services return
`ApiResponse<T>` from `ExHyperV.Tools`.

Related: `VmCreationParameters` is in `namespace ExHyperV.Models`,
`VmCreateService` is in `namespace ExHyperV.Services`. All three
namespaces are in the same assembly; no using-alias hacks needed.

### 13. Unit mismatch: memory is MiB and disk is GiB

`VmCreationParameters.MemoryMiB` is `long` in mebibytes (1024\u00b2 bytes).
`VmCreationParameters.DiskSizeGiB` is `long` in gibibytes (1024\u00b3 bytes).

The paste's schema used `memoryMB` and `diskGB`. If we kept those names,
T5 would either silently use wrong units (bugs) or need a translation
layer (noise). Fixed both now: schema uses `memoryMiB` and `diskGiB`.
Updated `profile-schema-reference.json` and ticket 01.

### 14. Test framework is MSTest, test placement under `Regression/Core/`

- `ExHyperV.Core.Tests.csproj` uses `MSTest.Sdk/4.5.2`. Not xUnit.
  Use `[TestClass]` / `[TestMethod]` / `Assert.*`.
- Test file layout is by component under
  `Regression/Core/<topic>Tests.cs`. Research tests land at
  `Regression/Core/Research/<topic>Tests.cs`.
- Fixture JSONs go as `<EmbeddedResource>` (pattern:
  `TestPlanning/TestCatalog.json`), read via
  `typeof(X).Assembly.GetManifestResourceStream(...)`. Avoids
  `CopyToOutputDirectory` surprises in trimmed CI runs.

### 15. `Management/VirtualMachines/Configuration/` does not exist at that path

The paste's directory listing claimed a `Configuration/` sibling of
`Instances/`. It does not exist. VM configuration is split between
`Instances/Creation/VmCreationParameters.cs` (creation-time) and other
subsystems (`Boot/`, `Checkpoints/`, `Memory/`, `Storage/`, `Network/`,
`Processor/`, etc.) under `VirtualMachines/`. T5 will find the right
touch points when it needs them; no blocker for T1.
