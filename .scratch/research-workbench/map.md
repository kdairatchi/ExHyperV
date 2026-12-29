# Research Workbench — Effort Map

Status: active
Owner: self
Started: 2026-12-29 (UTC)

A Hyper-V-backed research workbench for authorized bug-bounty validation,
local binary analysis, crash reproduction, and evidence capture. v0.1 ships
the Windows Binary Triage profile end-to-end, offline-by-default, host-side
adapters only, manual handoff for debuggers.

## Notes

- Workbench is a **new domain layer inside existing projects**, not a new
  csproj. Composes `Management/Host`, `Management/VirtualMachines/Instances`,
  `Business/Backends/ConsoleIpc`, `Infrastructure/Diagnostics`, `Common/Results`.
- Interfaces live in `src/ExHyperV.Core/Research/Abstractions/`.
  `Core/Contracts/` is a doc-generator subdirectory excluded from `<Compile>`
  and is NOT where runtime interfaces belong.
- MCP tools follow the existing `[McpServerToolType]` + `[McpServerTool]` +
  `[CoreBinding]` pattern (see `src/ExHyperV.Mcp/Tools/VmTools.cs`). New file:
  `src/ExHyperV.Mcp/Tools/ResearchTools.cs`.
- No new NuGet dependency in v0.1a. Profile schema validation hand-rolled over
  `System.Text.Json` + explicit POCO validator (trim-safe).
- Isolation defaults (clipboard=false, hostMounts=[], usb=false, passthrough=[],
  network=none) are schema `const` for offline profiles. `networked` requires
  a `scopeRecordId` in the run context — enforced in code, not docs.
- Adapters may only emit `ClaimType.Observation` or `ClaimType.Hypothesis`.
  Only an explicit human promotion step can produce `ClaimType.Confirmed`.
- Taxonomy links carry `kind: direct | contextual | unsupported` + source
  version ID. No auto-mapping.

## Decisions-so-far

See `decisions.md` for ADR-style records.

- **D1** Issue tracker: local markdown under `.scratch/<effort>/`
  (`docs/agents/issue-tracker.md`).
- **D2** Research interfaces live under `src/ExHyperV.Core/Research/Abstractions/`,
  not `Contracts/` (which is excluded from compile).
- **D3** `baseImage` is a required researcher-supplied input in v0.1. We do
  not curate a baseline VHDX in-repo. Future effort may add one.
- **D4** Slice split: 1a = T1–T4 + T10; 1b = T5–T8 + T11; T12 = manual-handoff
  tail.
- **D5** Profile validation = hand-rolled over `System.Text.Json`, no
  `JsonSchema.Net`. `profile.schema.json` ships as documentation reference.
- **D6** MCP tools register per existing `[McpServerTool]` + `[CoreBinding]`
  pattern. New file `Mcp/Tools/ResearchTools.cs`. No new `Mcp/Research/` folder.

## Fog

- Exact shape of `IEvidenceStore.verify` — hash-only or also schema-of-run.json.
  Resolve in T8.
- Where redaction rules live — per-profile only, or also a system default set.
  Resolve in T9 after looking at `Business/Backends/ConsoleIpc` guest file paths.
- Whether `research.*` MCP tools require `VmScopeGuard` like `vm_*` tools do,
  or get their own `ResearchScopeGuard`. Resolve in T11.
- How the researcher receives the manual-handoff descriptor — JSON blob
  returned from MCP, or a file written next to the evidence bundle. Resolve
  in T12.
- UniGetUI-style tool catalog surface (browse adapters, pick packs, stage
  into the lab at provision/boot time, verify by hash). **Deferred to Slice
  2.** The real design question is not UI — it is **per-lab install state**
  (`available-on-host` vs `ready-to-stage` vs `staged-in-lab-X` vs
  `cleared-by-reset`). UniGetUI installs globally; our labs are disposable,
  so the catalog cannot borrow that state model wholesale. Staging happens
  inside the guest through `Business/Backends/ConsoleIpc`, scheduled at
  provision time, not after the fact. Shipped packs the researcher can pick
  from: Windows Debug Stack (WinDbg + cdb/kd/ntsd, ProcDump, Sysinternals,
  DebugDiag, WPR/WPA, App Verifier + gflags, TTD, dumpbin); Windows Static
  (Ghidra, DiE, capa, LIEF, cwe_checker, x64dbg, ImHex, radare2); Linux
  Binary (GDB, readelf, strace, sanitizer collectors). `research/tool-packs/`
  will hold the default pack JSON, overlays at
  `%LOCALAPPDATA%\ExHyperV\Research\tool-packs\`. Do not create
  `.scratch/research-tool-catalog/` until a grill pass turns these ideas
  into decisions.

  **Precedent lives in the parent folder** (`C:\sandbox-tools\`):
  `sandbox-init.ps1` + `binary-bounty.wsb` already implement this workflow
  for Windows Sandbox. The pattern Slice 2 should port to Hyper-V:
  (a) mapped folders expose `C:\sandbox-tools\` into the guest as read-only
      `C:\tools\`, writable `C:\sandbox-targets\` into guest as `C:\targets\`
      — translates to Hyper-V guest services / ConsoleIpc file push plus a
      pre-staged iso/vhdx overlay (do NOT reuse `<MappedFolders>` semantics
      directly; Hyper-V enhanced session mounts are their own trust model);
  (b) LogonCommand runs `sandbox-init.ps1` — translates to a per-profile
      `steps[]` entry of type `provision` that invokes a guest script;
  (c) Sysinternals suite extracted from `SysinternalsSuite.zip` already on
      the host, added to `PATH`, desktop shortcuts for ProcMon / ProcExp /
      sigcheck — this is literally the Sysinternals pack;
  (d) Caido CA imported into `Cert:\LocalMachine\Root` + system proxy
      pointed at host LAN IP — this is the Web/API Manual Validation
      profile's provisioning, not the Binary Triage one. Caido CA at
      `C:\sandbox-tools\ca.crt` is reusable material;
  (e) Python + `pefile` via `winget` — a dependency of some packs
      (capa, LIEF Python bindings), not a pack of its own.

  **Additional runtime & capture packs to catalogue** (beyond the static
  analysis packs listed above): Runtime Instrumentation — Frida (user-mode
  hooking; dual-use for native and JS runtimes, also helpful on Electron
  apps and mobile pin unbypassing); TTD recording (already in Debug Stack);
  Time Travel Debugging live capture. Traffic Capture — mitmproxy (Python,
  TLS-intercepting, scriptable addons, machine-readable flow export),
  Fiddler Classic / Fiddler Everywhere (GUI TLS proxy), Burp Suite CE
  (if license permits bundling direction), tshark / Wireshark CLI (packet
  capture + dissector-driven JSON output via <c>-T ek</c>), pktmon on
  Windows (built-in, no install cost). These sit alongside Caido in the
  future Web/API Manual Validation profile, and some (Frida, tshark,
  pktmon) are also useful in Binary Triage for runtime behaviour capture.
  Design implication: the catalogue needs a <c>class</c> dimension
  (<c>static-analysis</c> / <c>debugging</c> / <c>runtime-instrument</c> /
  <c>traffic-capture</c> / <c>session-recording</c> / <c>evidence</c>) that
  cuts across the <c>side</c> dimension (host / guest / manual), so packs
  can be browsed by what they do, not just where they run.

- System-wide session recording as an extensible catalogue class.
  **Deferred to Slice 2** (same effort as the tool catalogue — same adapter
  contract, same per-lab install-state model). The researcher wants a
  "dashcam for the lab": a rolling capture of the whole session, with
  easy-access snapshots (last N seconds, last N minutes) that promote
  cleanly into the current run's evidence bundle. Shape:
  (a) <b>Capture classes</b> the catalogue should enumerate — Screen
      (frame capture via existing <c>Business/Console</c> session APIs on
      Hyper-V, OBS inside the guest as an alternative when enhanced session
      is allowed, Hyper-V's own replication snapshots as a background
      option); System Events (ETW providers on Windows via WPR, auditd on
      Linux via a guest collector); Interaction (PowerShell transcript,
      <c>Start-Transcript</c>, bash <c>HISTFILE</c>, optional keystroke
      log gated by a warning); Network (tshark/pktmon/mitmproxy rolling
      capture — overlaps with traffic-capture class so these two catalogue
      entries co-exist, not duplicate).
  (b) <b>Rolling buffer, not continuous storage</b> — fixed ring (e.g.
      300 s of screen, 60 min of events) always on when the lab is
      running, flushed on reset. <c>research_recording_snapshot_last(
      duration)</c> pins the current window into
      <c>evidence\&lt;runId&gt;\recordings\</c>; <c>research_recording_pin_to_evidence</c>
      hands a specific recording to a specific run.
  (c) <b>Easy access</b> MCP shape — the researcher invokes a single tool
      to grab "the last N seconds across everything that's armed" and it
      lands as hashed artefacts in the bundle, each tagged with its
      capture class.
  (d) <b>Redaction first</b> — keystroke / transcript captures must run
      through the profile's redaction rules before writing. A gated code
      <c>recording.keystrokes.redactionRequired</c> blocks the pack from
      arming until the profile declares a non-empty redaction list.
  (e) <b>Extensibility</b> — any third-party recording adapter implements
      the same <c>IToolAdapter</c> contract (T7) with a new
      <c>class: session-recording</c> metadata tag. Users add overlay
      catalogue entries at
      <c>%LOCALAPPDATA%\ExHyperV\Research\tool-catalog\recordings\*.json</c>.

- User-togglable safety gates with warnings and acknowledgements.
  **Deferred to a Slice 1c ticket** (not Slice 2 — the API shape needs to
  settle before T5/T11 depend on it, but it is small enough to land after
  the first green slice). The current T1 validator treats every rule as a
  hard error. The researcher wants each rule in one of three tiers:
  (a) <b>Invariants</b> that are not overridable (guest-side execution
      must go through <c>Business/Backends/ConsoleIpc</c>; adapters cannot
      emit <c>ClaimType.Confirmed</c>; evidence cannot be written outside
      the bundle root; manifest cannot be renamed by a tool).
  (b) <b>Default-strict gates</b> which are overridable with an explicit
      run-time <c>acknowledgements[{code, reason}]</c> entry: offline-mode
      clipboard/hostMounts/USB/passthrough/enhancedSession; sentinel
      baseImage rejection; start/destroy confirmation tokens;
      networked-mode <c>scopeRequired</c>. Acknowledgements are recorded
      verbatim in <c>run.json.acknowledgements[]</c>.
  (c) <b>Preferences</b> that only warn (resource sizing above host
      capacity, retention above 365 days, unknown adapter versions).
  Implementation sketch: rename <c>ProfileValidationError</c> to
  <c>ProfileValidationFinding(Code, Path, Message, Severity)</c> where
  <c>Severity = Error | Warning | Preference</c>; add a
  <c>SafetyPolicy</c> record resolved from system defaults → user
  defaults (<c>%LOCALAPPDATA%\ExHyperV\Research\safety-policy.json</c>) →
  per-profile policy → per-run <c>acknowledgements</c>. Loader returns
  success when <c>Errors</c> list is empty, even if Warnings/Preferences
  present; run-start refuses until every Warning is acknowledged.
  Existing T1 code stays — follow-up ticket enriches the shape without
  breaking the current <c>ApiResponse&lt;Profile&gt;.Fail(code+message)</c>
  surface (we keep the first-error string for backwards compatibility and
  add a <c>Data.Findings</c> accessor).
  Important divergence: their WSB config has `ClipboardRedirection=Enable`
  and default networking (host NAT). Our Binary Triage profile has
  `clipboard: false` + offline isolation. These describe **different
  profiles**, not a conflict. The Web/API Manual Validation profile (future)
  would keep clipboard + proxy on.

## Resolved

- VM creation accepts researcher VHDX via `DiskMode=1 + CreateDifferencingDisk=true`.
  Baseline is read-only; lab writes to a `.vhdx` child in the lab workspace.
  Ticket 06 unblocked. See `corrections.md` entry 11 and ticket 06.
- `ApiResponse<T>` is in `namespace ExHyperV.Tools`, not the file path.
- Schema units are MiB/GiB (matching `VmCreationParameters`). Fixed in
  `profile-schema-reference.json` before T1.
- Built-in profile ships with a `REPLACE_ME` sha256 that fails regex
  validation — gate against "tests pass for the wrong reason".
- Test framework is MSTest, tests live at `Regression/Core/Research/`,
  fixtures ship as `EmbeddedResource`.
- Namespace convention: all Core research types share flat
  `ExHyperV.Research` (ADR-007). Matches `ExHyperV.ConsoleIpc` precedent.
- Any future Research UI work must use existing design tokens
  (`Assets/Styles.xaml`, `Tokens.json`) and pass the sync gates named in
  `AGENTS.md` — see ADR-008 in `decisions.md`.
- "Togglable gates with warnings" promoted from fog to ticket 13
  (Slice 1c). Severity tiers + `SafetyPolicy` + per-run acknowledgements.
  T1 wire shape stays compatible. **Blocked on T05** — acknowledgements
  extend T05's run manifest, not a parallel structure.
- ArchitectureTests is a **per-ticket gate**, not just T1's. Every new
  test class must carry `[TestClass]` + `[TestCategory("Regression")]`
  and its methods must use `[TestMethod]` (not `[DataTestMethod]`,
  which MSTest 4.5 deprecated — MSTEST0044). Verified green after
  T1 added `ProfileLoaderTests`; same gate applies to T2's resolver
  tests and every ticket after.
- Lab checkpoints promoted from design conversation to ticket 14
  (Slice 1b). Hyper-V native `Checkpoint-VM` / `Restore-VMCheckpoint`
  as the primitive; three-layer model (base image / lab diff disk /
  named checkpoints). Default policy = auto-checkpoint after the last
  `provision` step so every run starts from the "tools installed"
  state. Adds `checkpoints` block to profile schema v0.1.1 → v0.1.2.
  Blocked on T05 + T06 (manifest + lab shape must exist first).

## Frontier

Pick the lowest-numbered open, unblocked, unclaimed ticket.
See `issues/` for individual files.
