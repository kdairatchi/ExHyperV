# 13 — Settings system: togglable gates, limits, allowed values, paths

Status: needs-triage
Type: task
Slice: 1c
Original ID: (new, promoted from fog)
Blocked by: 01, 02, 04, 05
Size: L

## Sequencing note (read before picking this up)

`acknowledgements[]` lives on a run. Ticket 05 (run lifecycle) is what
creates that record and its manifest already carries a `confirmations[]`
array (start/destroy, plus `network` for networked profiles — see
schema + T1 fixtures). This ticket should **extend 05's existing
manifest shape**, not introduce a parallel concept:

- If 05's manifest has `confirmations: string[]` (names only),
  13 extends it to `confirmations: Array<{ code, reason, ackedAt }>`
  and migrates old shape forward in a single migration step.
- If 05 already uses the object shape, 13 just adds the `severity`
  consumer and the policy file.

Read T05's manifest shape first. If 05 is not yet merged when this
ticket is picked up, pause and finish 05 first. Designing severity
tiers before the run model exists guarantees rework.

## Outcome

Every hardcoded constant in the Research subsystem becomes a setting the
researcher can see and change — with a warning when the change is unsafe
and a run-time acknowledgement when a warning-tier rule would otherwise
block. Nothing the researcher can set is silently locked.

The system has four orthogonal setting categories; each layer resolves
in the order **system default → user → per-profile → per-run**:

- A. **SafetyPolicy** — validation-rule severity (Error / Warning /
     Preference / Skipped). Downgrading a rule lets an otherwise invalid
     profile load; the resulting Warning requires an explicit
     `acknowledgements[{code, reason}]` entry to start a run.
- B. **LimitPolicy** — numeric bounds (vCPU max, memory/disk range,
     retention max, extends chain depth, max tool/step/fixture count).
- C. **AllowedValues** — enum extensions (new `osFamily`, new step
     `type`, new confirmation name, new tool `side`).
- D. **PathConfig** — overlay locations, evidence root, workspace root,
     tool-pack catalogue roots.

**Invariants still never overridable** (ADR-boundary — no setting can
downgrade these to Warning or Skipped):

- Guest-side execution must go through `Business/Backends/ConsoleIpc`.
- Adapters cannot emit `ClaimType.Confirmed`.
- Evidence cannot be written outside the bundle root.
- `manifest.sha256` cannot be renamed or relocated by an adapter.
- The sentinel `profile.baseImage.sha256.pattern` stays Error — the user
  overlays the sentinel with a real hash, not disables the check.
- The hash algorithm for `resolvedProfileSha256` stays SHA-256 (the
  contract is about reproducibility, not cryptographic agility).

## Inventory — what currently hardcodes values that must become settings

### Validation rule codes (from `ProfileValidator`, T1)

Every rule listed below emits a dotted code today. Each code becomes a key
in `SafetyPolicy.Overrides`. Default severity shown; column "Overridable"
says whether `SafetyPolicy` may downgrade it.

| Rule code | Default | Overridable |
|---|---|---|
| `profile.id.required` | Error | no (identity) |
| `profile.id.pattern` | Error | yes (loosen slug rule via AllowedValues/LimitPolicy) |
| `profile.revision.minimum` | Error | yes |
| `profile.name.required` | Error | yes |
| `profile.osFamily.required` | Error | no (identity) |
| `profile.osFamily.enum` | Error | yes (add via AllowedValues) |
| `profile.extends.pattern` | Error | yes |
| `profile.isolation.mode.required` | Error | no |
| `profile.isolation.mode.enum` | Error | yes (add via AllowedValues) |
| `profile.baseImage.id.required` | Error | yes |
| `profile.baseImage.version.required` | Error | yes |
| `profile.baseImage.sha256.required` | Error | yes |
| `profile.baseImage.sha256.pattern` | Error | **no** (sentinel) |
| `profile.resources.vcpu.range` | Error | yes (via LimitPolicy bounds) |
| `profile.resources.memoryMiB.range` | Error | yes |
| `profile.resources.diskGiB.range` | Error | yes |
| `profile.integration.clipboard.offlineConst` | Error | yes |
| `profile.integration.usb.offlineConst` | Error | yes |
| `profile.integration.hostMounts.offlineEmpty` | Error | yes |
| `profile.integration.passthrough.offlineEmpty` | Error | yes |
| `profile.integration.enhancedSession.offlineConst` | Error | yes |
| `profile.confirmations.networkRequired` | Error | yes |
| `profile.confirmations.item.enum` | Error | yes (via AllowedValues) |
| `profile.confirmations.unique` | Error | yes |
| `profile.tools.item.adapter.required` | Error | yes |
| `profile.tools.item.version.required` | Error | yes |
| `profile.tools.item.side.required` | Error | yes |
| `profile.tools.item.side.enum` | Error | yes (via AllowedValues) |
| `profile.tools.item.verify.sha256.pattern` | Error | yes |
| `profile.steps.minItems` | Error | yes |
| `profile.steps.item.id.required` | Error | yes |
| `profile.steps.item.id.unique` | Error | yes |
| `profile.steps.item.type.required` | Error | yes |
| `profile.steps.item.type.enum` | Error | yes (via AllowedValues) |
| `profile.evidence.retentionDays.range` | Error | yes (via LimitPolicy) |
| `profile.schemaVersion.unsupported` | Error | no (migration contract) |

### Numeric limits (from `ProfileValidator` + `ProfileResolver` T2)

| Key | Default | Overridable |
|---|---|---|
| `limits.vcpu.min` / `vcpu.max` | 1 / 64 | yes |
| `limits.memoryMiB.min` / `memoryMiB.max` | 512 / 262144 | yes |
| `limits.diskGiB.min` / `diskGiB.max` | 10 / 4096 | yes |
| `limits.retentionDays.min` / `retentionDays.max` | 1 / 3650 | yes |
| `limits.extendsChain.maxDepth` (T2) | 8 | yes |
| `limits.tools.maxCount` | 64 | yes |
| `limits.steps.maxCount` | 128 | yes |

### Allowed-value sets (string enums)

| Key | Default | Extensible via AllowedValues? |
|---|---|---|
| `allowed.osFamily` | windows\|linux\|any | yes (append) |
| `allowed.isolation.mode` | offline\|private\|networked | yes (append — but a new mode must be mapped to safety invariants) |
| `allowed.confirmations` | start\|destroy\|network | yes |
| `allowed.step.type` | preflight\|provision\|run\|collect\|sanitize\|reset\|manual | yes |
| `allowed.tool.side` | host\|guest\|manual | yes |

### Regex patterns

| Key | Default | Overridable |
|---|---|---|
| `patterns.id` | `^[a-z0-9][a-z0-9-]{2,63}$` | yes (via AllowedValues) |
| `patterns.adapter` | `^[a-z0-9][a-z0-9-]{1,63}$` | yes |
| `patterns.step.id` | `^[a-z0-9][a-z0-9-]{1,63}$` | yes |
| `patterns.sha256` | `^[a-f0-9]{64}$` | **no** (algorithm contract) |

### Resource/path constants (from `ProfileLoader`, future adapters)

| Key | Default | Overridable |
|---|---|---|
| `paths.builtInResourcePrefix` | `ExHyperV.Research.Profiles.` | no (assembly layout) |
| `paths.builtInResourceSuffix` | `.profile.json` | no |
| `paths.overlay.profiles` | `%LOCALAPPDATA%\ExHyperV\Research\profiles\` | yes |
| `paths.overlay.safetyPolicy` | `%LOCALAPPDATA%\ExHyperV\Research\safety-policy.json` | yes |
| `paths.overlay.limitPolicy` | `%LOCALAPPDATA%\ExHyperV\Research\limit-policy.json` | yes |
| `paths.overlay.allowedValues` | `%LOCALAPPDATA%\ExHyperV\Research\allowed-values.json` | yes |
| `paths.overlay.toolPacks` | `%LOCALAPPDATA%\ExHyperV\Research\tool-packs\` | yes |
| `paths.workspaces` | `%LOCALAPPDATA%\ExHyperV\Research\labs\` | yes |
| `paths.evidence` | `%LOCALAPPDATA%\ExHyperV\Research\evidence\` | yes |

### Composition semantics (T2 resolver — harder to make a setting)

- Deep-merge for objects, append for arrays with per-element `"replace": true` marker, scalar replace. These are **not** turned into settings; they are the composition contract. Changing them would silently reinterpret every overlay. Codes still emit on violations (cycle, missing parent, too deep) so severity can be toggled.

## Files to touch

Numbered relative to the four categories above. All under namespace
`ExHyperV.Research` (ADR-007).

- `Abstractions/ProfileValidationFinding.cs` — record
  `(string Code, string Path, string Message, ValidationSeverity Severity)`.
- `Abstractions/ValidationSeverity.cs` — enum
  `Error | Warning | Preference | Skipped`.
- `Abstractions/SafetyPolicy.cs` — record carrying
  `IReadOnlyDictionary<string, ValidationSeverity> Overrides`.
- `Abstractions/LimitPolicy.cs` — record with the numeric limits named
  in the inventory above; each nullable, defaults applied when missing.
- `Abstractions/AllowedValues.cs` — record with `IReadOnlySet<string>`
  per enum (osFamily, isolation.mode, confirmations, step.type, tool.side).
- `Abstractions/PathConfig.cs` — record with every path listed; each
  nullable with a documented default.
- `Abstractions/ResearchSettings.cs` — top-level composition of the four
  plus a `GetEffective()` that resolves the four-layer precedence.
- `Abstractions/Acknowledgement.cs` — record `(string Code, string Reason)`.
- `Profiles/SettingsLoader.cs` — loads
  `%LOCALAPPDATA%\ExHyperV\Research\*.json` with defaults when absent.
  No new NuGet dependency; same source-gen JSON approach as T1.
- Extend `Profiles/ProfileValidator.cs`:
  - Take `ResearchSettings` by parameter.
  - Rule emits a `ProfileValidationFinding` whose `Severity` is
    `settings.Safety.GetSeverity(code, defaultSeverity)`.
  - Numeric range rules read bounds from `settings.Limits` rather than
    the literal constants.
  - Enum rules consult `settings.AllowedValues` for membership.
- Extend `Profiles/ProfileLoader.cs`:
  - Overload `Validate(Profile, ResearchSettings? settings = null)`.
  - Keep the parameterless `Validate(Profile)` as a wrapper that loads
    system defaults.
  - Add `ValidateAll` returning the full finding list for the UI/MCP.
- Extend `Abstractions/IResearchProfileStore.cs` with the new overload.
- `Profiles/AcknowledgementChecker.cs` — given findings + acknowledgements,
  return the set of unsatisfied warnings (missing ack or wrong code).

## MCP surface (to be added to ticket 10)

- `research_settings_get` (read-only) → effective settings for current layer.
- `research_settings_set` (mutating) → update user layer; writes JSON file.
- `research_settings_reset` (mutating) → drop a key from user layer.
- Per-profile override is already expressible in the profile JSON
  (new optional top-level `settings` block in schema v0.1.1 — see ticket 02a).

## Tests

- `SafetyPolicyTests.cs` — downgrade fixture; invariants cannot be
  downgraded; sentinel cannot be downgraded.
- `LimitPolicyTests.cs` — expand memory max; profile that was invalid
  passes with the new limit.
- `AllowedValuesTests.cs` — add a step type; profile with the new type
  validates.
- `AcknowledgementCheckerTests.cs` — missing ack blocks; matching ack
  passes; mismatched code blocks.
- `ResearchSettingsPrecedenceTests.cs` — four-layer resolution
  (system → user → profile → run), per-category.

Existing T1 and T2 tests stay green: when no settings are supplied, the
defaults produce byte-identical behaviour. Add a regression test that
loads every T1 fixture with default settings and asserts the same codes.

## Notes

- Keep every rule code dotted and stable. The UI toggle list keys off
  them. Changing a code is a breaking change for user settings files.
- `SettingsLoader` logs via `CoreDiagnostics.Report` whenever it applies
  a user override, so audit trails show the researcher turned a gate
  off. Never silent.
- Preference-tier findings do not block anything; they only surface in
  `ValidateAll` output for the UI to annotate. Do not lose them in the
  `ApiResponse.Error` string.
- Schema version `0.1.1` adds an optional `settings` block for per-profile
  overrides — ticket 02a or a dedicated ticket lands that bump.
- Future ticket: UI (Research page in `ExHyperV.App`) renders every
  toggle as a checkbox with a warning sheet when unsafe (ADR-008 design
  tokens). No hardcoded hex values, no ad-hoc dialogs.
