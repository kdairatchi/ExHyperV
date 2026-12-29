# 02 — Resolved profile with `extends` composition and canonical hash (T2)

Status: ready-for-agent
Type: task
Slice: 1a
Original ID: T2
Blocked by: 01
Size: S

## Outcome

Resolve a profile against its chain of `extends` parents, produce a
`ResolvedProfile` whose canonical JSON serialisation hashes to a stable
SHA-256 (the `resolvedProfileSha256` recorded in `run.json`).

**Params `{{token}}` substitution deferred to a follow-up ticket** (02a).
None of our v0.1a built-in profiles use param tokens, and substitution
adds real complexity (string walk, missing-key detection, ordering of
substitution vs. hash). Splitting lets T2 ship small and lets T02a be
reviewed on its own merits.

## Files to touch

New under `src/ExHyperV.Core/Research/Profiles/`:

- `ProfileResolver.cs` — takes `IResearchProfileStore` + a leaf id, walks
  `extends`, composes.
- `CanonicalProfileJson.cs` — deterministic serialization: sorted property
  keys, no trailing whitespace, UTF-8, no BOM.

New under `src/ExHyperV.Core/Research/Abstractions/`:

- `ResolvedProfile.cs` — carries the merged POCO + `Sha256` string.

Tests at `src/ExHyperV.Core.Tests/Research/Profiles/`:

- `ProfileResolverTests.cs` — parent + child; scalar override; array append;
  element-level `"replace": true`; circular `extends` rejected; missing parent
  rejected.
- `CanonicalProfileJsonTests.cs` — property order stability; same POCO → same
  bytes → same hash.

## Test expectations

- Resolving the same profile twice produces byte-identical canonical JSON.
- Hash is stable across runs.
- Circular `extends` returns `Outcome.Failed` with code `profile.extends.cycle`.

## Notes

- Composition rules: child scalar overrides parent; child array appends to
  parent; an array element may carry `"replace": true` at its root to mean
  "wipe parent and take only children listed here".
- `params` resolution is simple `{{token}}` substitution against the
  resolved `params` map; missing tokens fail closed.
