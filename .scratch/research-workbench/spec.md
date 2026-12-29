# Research Workbench v0.1 — Spec

## Problem

Hyper-V lab setup for authorized bug-bounty and binary-analysis work is manual,
error-prone, and produces unreproducible evidence. Researchers need a
profile-driven, safe, auditable path from sample → disposable VM → observation
→ evidence bundle → reset.

## Goals

1. Versioned, composable profiles with schema-backed validation and user
   overrides (built-ins in-repo, user overrides in `%LOCALAPPDATA%\ExHyperV\Research\profiles\`).
2. Preflight that composes the existing host probes
   (`Host.HyperV`, `Host.Memory`, `Host.Storage`, `Host.Network`) and
   **fails closed** on missing capabilities.
3. Disposable labs from pinned baseline images with isolation flags enforced
   in code, not documentation.
4. Typed adapter contract with `metadata`, `preflight`, `run`, `collect`,
   `sanitize`, `cleanup`. Host-side adapters first; manual descriptor for
   debuggers (WinDbg/cdb, ProcDump) in v0.1.
5. Hash-verified, redacted, private evidence bundles. Every run writes a
   `run.json` manifest; every artifact is SHA-256 hashed; a bundle `.sha256`
   file allows post-hoc verification.
6. Explicit confirmation tokens for `start` and `destroy`; scope-record gate
   for any profile with `isolation.mode = "networked"`.
7. Taxonomy references (CWE, CAPEC, OWASP WSTG, MITRE ATT&CK) are stored as
   separate versioned links with `kind: direct | contextual | unsupported`.
   No one-to-one auto-mappings.

## Non-goals (v0.1)

- No auto-exploitation, no target scanning, no host execution of samples.
- No multi-agent `/implement-spec` run.
- No `ExHyperV.App` UI page in v0.1. A later slice can add a page over the
  same Core service layer.
- No networked profiles without a scope record.
- No guest-side debugger automation beyond a manual descriptor.
- No baseline VHDX curation in-repo. Researcher supplies `baseImage`.

## Safety invariants (enforced in code)

- Profile schema has `const` values for offline isolation:
  `clipboard: false`, `hostMounts: []` (maxItems 0), `usb: false`,
  `passthrough: []` (maxItems 0), `enhancedSession: false`.
- `isolation.mode = "networked"` requires `confirmations` to include
  `"network"` **and** the run context to carry a `scopeRecordId`.
- Start and destroy both require a confirmation token derived from the plan
  hash (prevents stale-plan execution).
- Adapters run host-side only for hashing/metadata in v0.1. Any guest-side
  execution goes through `Business/Backends/ConsoleIpc`.
- Evidence root is under `%LOCALAPPDATA%\ExHyperV\Research\evidence\<runId>\`
  (private). The redaction report lists every artifact and its status
  (`clean | redacted | review-required`).

## Domain model

```
Profile  →  ResolvedProfile  →  LabPlan  →  Lab (VM+network+tools)
                                               ↓
                          Run  →  EvidenceBundle  →  Reset
```

First-class records: `ScopeRecord`, `TaxonomyLink`, `Confirmation`,
`RedactionPolicy`, `ToolMetadata`, `AdapterRunResult`.

## Namespaces

Core repo convention is **flat, by subsystem** — `ExHyperV.ConsoleIpc`,
`ExHyperV.Services`, `ExHyperV.Models`, `ExHyperV.Tools`,
`ExHyperV.Infrastructure.Interop`. The project name (`ExHyperV.Core`) does
NOT appear in any namespace. Research matches:

| Concern | Namespace |
|---|---|
| All Core research types (records, services, loader, validator, adapters, evidence, runs, taxonomy) | `ExHyperV.Research` |
| MCP tools | `ExHyperV.Mcp.Tools` (file `ResearchTools.cs`) |

Folders under `src/ExHyperV.Core/Research/` (Abstractions, Profiles, Labs,
Runs, Evidence, Adapters, Preflight, Taxonomy) organise code visually but
share the single `ExHyperV.Research` namespace. This matches how
`Business/Backends/ConsoleIpc/` all lives in `ExHyperV.ConsoleIpc`.

**Dependencies that cross into other namespaces:**

- `ApiResponse<T>` and `ApiResponse` live in `namespace ExHyperV.Tools`
  (file at `Common/Results/ApiResponse.cs` — the file path does not match
  the namespace, which is a repo convention here). Research services
  return `ApiResponse<T>` from that namespace.
- Models like `VmCreationParameters`, `VmCreationOptions` live in
  `namespace ExHyperV.Models` and `namespace ExHyperV.Services`.
  Lab service takes them by reference, does not re-declare.

## MCP surface

Mirror the existing pattern: one class with `[McpServerToolType]`, methods
with `[McpServerTool(Name = "...", Title = "...", ReadOnly = ...)]` and
`[CoreBinding(typeof(...), nameof(...), ...)]`.

| Tool name | Core binding | Read-only |
|---|---|---|
| `research_profile_list` | `IResearchProfileStore.List` | yes |
| `research_profile_get` | `IResearchProfileStore.Get` | yes |
| `research_profile_validate` | `IResearchProfileStore.Validate` | yes |
| `research_plan` | `IResearchLabService.Plan` | yes |
| `research_lab_create` | `IResearchLabService.CreateAsync` | no |
| `research_lab_status` | `IResearchLabService.GetStatusAsync` | yes |
| `research_lab_reset` | `IResearchLabService.ResetAsync` | no |
| `research_run_start` | `IResearchRunService.StartAsync` | no |
| `research_run_status` | `IResearchRunService.GetStatusAsync` | yes |
| `research_evidence_collect` | `IEvidenceStore.CollectAsync` | no |
| `research_evidence_verify` | `IEvidenceStore.VerifyAsync` | yes |
| `research_taxonomy_search` | `ITaxonomyCatalog.Search` | yes |
| `research_scope_record` | `IResearchRunService.RecordScopeAsync` | no |

## Profile schema (reference)

See `profile-schema-reference.json` in this directory. Key points:

- `schemaVersion: "0.1.0"` (migration table in `ProfileMigrations`).
- `id: ^[a-z0-9][a-z0-9-]{2,63}$`.
- `revision: integer ≥ 1`. Must bump on any semantic change.
- `extends: <profile-id>` composes; child scalars override, child arrays
  append unless an element has `"replace": true` at the array root.
- `baseImage: { id, version, sha256 }` — required. Researcher-supplied.
- `isolation.mode: offline | private | networked`. Offline defaults enforced
  by `const`/`maxItems: 0`.
- `tools[]: { adapter, version, side: host|guest|manual, verify?: { sha256?, signature? } }`.
- `steps[]: { id, type: preflight|provision|run|collect|sanitize|reset|manual, adapter?, confirm?: bool }`.
- `evidence: { collect: string[], redact: string[], retentionDays: int }`.
- `params: { ... }` — free-form bag used by adapters via resolver.
- `resources: { vcpu, memoryMiB, diskGiB }` — units match
  `VmCreationParameters` (mebibytes, gibibytes). Do not confuse with MB/GB.

## Built-in profile (windows-binary-triage)

Shipped at `research/profiles/windows-binary-triage.profile.json`:

- `osFamily: "windows"`
- `isolation.mode: "offline"` with all defaults
- `confirmations: ["start", "destroy"]`
- `tools`: `hash-metadata` (host, built-in), `procdump-manual` (manual,
  descriptor-only), `windbg-cdb-manual` (manual, descriptor-only)
- `steps`: `preflight → provision → run (hash-metadata) → collect → manual (handoff)`
- `evidence.redact`: `cookie`, `authorization`, `set-cookie`, `password`,
  `reset-token`, `email`, `ssn`
- `evidence.retentionDays: 30`
- `baseImage.sha256`: required; researcher supplies when calling `research_plan`

**The shipped built-in is intentionally invalid.** Its `baseImage.sha256`
is the sentinel string `"REPLACE_ME"` which fails the schema regex
`^[a-f0-9]{64}$`. Loading it returns `ApiResponse.Fail` with code
`profile.baseImage.sha256.pattern` until a researcher provides an overlay
profile at `%LOCALAPPDATA%\ExHyperV\Research\profiles\windows-binary-triage.profile.json`
(or passes `baseImage` directly to `research_plan`) with a real 64-hex
SHA-256. This prevents accidentally shipping a profile that points at a
nonexistent image — tests that pass for the wrong reason are blocked by
construction.

## Evidence layout

```
%LOCALAPPDATA%\ExHyperV\Research\evidence\<runId>\
├── run.json
├── artifacts\
│   ├── <name>.<ext>
│   └── ...
├── redaction.json
├── notes.md
└── manifest.sha256
```

`run.json` fields: `runId` (UUIDv7), `utcStarted`, `utcEnded`, `profileId`,
`profileRevision`, `resolvedProfileSha256`, `vmId`, `imageId`, `imageSha256`,
`toolVersions[]`, `inputs[{path, sha256, size}]`, `steps[]`, `results[]`,
`taxonomyLinks[]`, `redactionStatus`, `scopeRecordId?`.

## Acceptance (end of Slice 1b)

A researcher can:

1. `research_profile_list` and see `windows-binary-triage`.
2. `research_profile_validate` an invalid profile and get a human-readable
   rejection.
3. `research_plan` with a researcher-supplied `baseImage` and see the full
   VM / network / tool / step plan with isolation flags.
4. `research_lab_create` after preflight passes, producing a VM named
   `research-<profile-id>-<shortRunId>`.
5. `research_run_start` on an owned fixture PE file and receive an
   `AdapterRunResult` with SHA-256, size, PE header summary, `ClaimType.Observation`.
6. `research_evidence_collect` and see a bundle with `manifest.sha256`.
7. `research_evidence_verify` and get a pass.
8. `research_lab_reset` with a confirmation token and see the VM destroyed.
9. Re-run from `run.json` and produce byte-identical hashes (modulo
   timestamps).

Tests: schema rejection of unsafe profiles; scope gate rejection without
`scopeRecordId` for networked mode; confirmation-token mismatch rejected;
evidence verifier detects tamper.

## Out of scope for this spec

- Linux Binary Triage, Web/API Manual Validation, Local Crash Reproduction
  profiles: schema-ready but no built-ins in v0.1.
- Ghidra, DiE, capa, LIEF, cwe_checker, x64dbg, ImHex, radare2 adapters:
  reserved in the tool matrix, not implemented.
- Caido / Playwright / HAR / OBS integrations: later effort.
- `ExHyperV.App` Research page.
- `ExHyperV.Server` HTTP parity.
