# 01 — Profile schema, loader, and POCO validator (T1)

Status: ready-for-agent
Type: task
Slice: 1a
Original ID: T1
Blocked by:
Size: S

## Outcome

Load a profile JSON from disk, validate it against the v0.1.0 schema rules
in `ProfileValidator`, return `ApiResponse<Profile>` from
`namespace ExHyperV.Tools`. Fail closed on any schema violation with a
machine-readable `Code` (dotted path like `profile.baseImage.sha256.pattern`)
plus a human-readable `Error`.

## Files to touch

New under `src/ExHyperV.Core/Research/`:

- `Abstractions/IResearchProfileStore.cs` — `List`, `Get`, `Validate`,
  `TryLoadAsync`. All return `ApiResponse<T>` where relevant.
- `Abstractions/Profile.cs` — top-level record (immutable).
- `Abstractions/ProfileIsolation.cs`
- `Abstractions/ProfileBaseImage.cs`
- `Abstractions/ProfileResources.cs` — fields `Vcpu`, `MemoryMiB`, `DiskGiB`.
- `Abstractions/ProfileIntegration.cs`
- `Abstractions/ProfileTool.cs` + `ProfileToolVerification.cs`
- `Abstractions/ProfileStep.cs`
- `Abstractions/ProfileEvidence.cs`
- `Abstractions/ProfileValidationError.cs` — `(string Code, string Path, string Message)`.
- `Profiles/ProfileLoader.cs` — reads file, invokes migration, dispatches to validator.
- `Profiles/ProfileValidator.cs` — explicit rule methods, one per constraint.
- `Profiles/ProfileMigrations.cs` — single entry for `0.1.0`; anything else
  returns `ApiResponse<Profile>.Fail(..., kind: ApiErrorKind.Unsupported, code: profile.schemaVersion.unsupported)`.
- `Profiles/ProfileJsonContext.cs` — `[JsonSerializable]` source-gen context
  for all POCOs. Set `GenerationMode = JsonSourceGenerationMode.Metadata`,
  `UseStringEnumConverter = true`.

Namespace: everything under `ExHyperV.Core.Research.*`. Reference
`ApiResponse` as `using ExHyperV.Tools;`.

Schema file: `research/profiles/profile.schema.json`
(copy verbatim from `.scratch/research-workbench/profile-schema-reference.json`).

Built-in profile: `research/profiles/windows-binary-triage.profile.json`
intentionally **invalid out-of-box** (sentinel pattern from the user review):

- `baseImage.sha256 = "REPLACE_ME"` — fails schema regex `^[a-f0-9]{64}$`.
- `baseImage.id = "REPLACE_ME"` and `baseImage.version = "REPLACE_ME"` —
  schema-valid strings, obviously fake.
- `description` carries a one-liner telling the researcher to overlay
  a real `baseImage` block before `research_plan`.

The profile loads but **fails validation** with code
`profile.baseImage.sha256.pattern`. A real overlay flips it to valid.

Tests at `src/ExHyperV.Core.Tests/Regression/Core/Research/`:

- `ProfileLoaderTests.cs` — MSTest `[TestClass]`.
- Fixture JSONs at `Regression/Core/Research/Fixtures/*.profile.json`,
  included as `<EmbeddedResource>` (pattern:
  `TestPlanning/TestCatalog.json`). Read via
  `typeof(ProfileLoaderTests).Assembly.GetManifestResourceStream(...)`.

Fixtures to ship:

1. `valid-offline.profile.json` — minimal valid profile (not the built-in).
2. `missing-schema-version.profile.json`.
3. `bad-id.profile.json` — e.g. `"id": "UpperCase"`.
4. `bad-sha256-length.profile.json` — 63-hex string.
5. `bad-sha256-sentinel.profile.json` — `REPLACE_ME` (same case as built-in).
6. `offline-with-clipboard.profile.json` — offline mode + `clipboard: true`.
7. `networked-without-confirmation.profile.json` — networked mode missing
   `network` in `confirmations`.
8. `unknown-schema-version.profile.json` — `"schemaVersion": "9.9.9"`.
9. `negative-revision.profile.json`.
10. `bad-step-type.profile.json` — `"type": "frobnicate"`.

The Core.Tests csproj gains one `<EmbeddedResource Include="Regression/Core/Research/Fixtures/*.json" />`
line next to the existing `TestPlanning/TestCatalog.json` entry.

## Test expectations

- `LoadBuiltIn_WindowsBinaryTriage_FailsSentinelValidation` — loading
  `research/profiles/windows-binary-triage.profile.json` returns
  `ApiResponse<Profile>.Fail` with `Code = "profile.baseImage.sha256.pattern"`.
  This is the "no test passes for the wrong reason" gate.
- `LoadValidOfflineFixture_Succeeds` — returns `Success && HasData` with
  the loaded `Profile`.
- Each invalid fixture has one matching `[DataRow]`-driven test method
  asserting `Code` and `Path`.
- Loader is trim-safe: no reflection-based `JsonSerializer` overloads;
  every deserialization goes through the source-generated context.

## Notes

- `ProfileValidator` is a plain class with explicit if/else — no third-party
  schema lib (ADR-003).
- Keep the file small (one rule per private method). Prefer early-return
  over nested conditionals.
- Do not resolve `extends` here. That's T2.
- Do not emit a `CoreDiagnostics.Report` call directly — `ApiResponse.Fail`
  already does. Just pass the right `kind`, `source`, and `code`.
- Generation 2 and `IsolationType = "Disabled"` are VM-hardware isolation
  types from `VmCreationParameters`. Our schema's `isolation.mode` is a
  **different concept** (networking isolation). Do not conflate.
