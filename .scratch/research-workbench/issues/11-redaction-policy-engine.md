# 11 — Redaction policy engine and status recording (T9)

Status: needs-triage
Type: task
Slice: 1c
Original ID: T9
Blocked by: 09
Size: M

## Outcome

Given an `EvidenceBundle` and a `RedactionPolicy` (profile-defined +
system defaults), rewrite in-place every text artifact (`.json`, `.har`,
`.log`, `.txt`, `.md`, `.csv`) stripping matched patterns. Produce
`redaction.json` listing per-artifact status (`clean | redacted |
review-required`) and the patterns applied. Re-hash and update
`manifest.sha256`.

## Files to touch

New under `src/ExHyperV.Core/Infrastructure/Security/`:

- `Redaction/RedactionPolicy.cs`
- `Redaction/RedactionEngine.cs`
- `Redaction/RedactionResult.cs`
- `Redaction/BuiltInRedactions.cs` — cookies, authorization headers,
  set-cookie, bearer tokens, password fields, reset links, email,
  typical US SSN shape.

Compose from (new):

- `Common/IO/StreamHashing` (added in ticket 04).

Tests at `src/ExHyperV.Core.Tests/Infrastructure/Security/Redaction/`:

- `RedactionEngineTests.cs` — HAR with cookies → cookies redacted; JSON
  with bearer token → token redacted; plain log with email → email
  redacted; binary artifact (.dmp) → `review-required`.

## Test expectations

- Redaction never touches binary artifacts; marks them `review-required`.
- Patterns are declarative (regex + replacement). No evaluation of user
  input as regex at MCP boundary.
- Updating `manifest.sha256` is atomic: write to `.tmp`, fsync, rename.

## Notes

- Scope: this is defensive. Researchers may still forget to redact
  manually-captured screenshots. UI for review comes in a later slice.
- `review-required` is explicit in `run.json.redactionStatus`.
