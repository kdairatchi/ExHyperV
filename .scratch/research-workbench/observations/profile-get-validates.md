# Observation — `research_profile_get` validates on load

**Status**: observation, **not** a new implementation ticket. User
decision 2026-12-30: "Record the profile template inspection
usability issue as an observation, not a new implementation ticket."

## What happened

During the 2026-12-30 walkthrough, calling the MCP tool
`research_profile_get` with id `windows-binary-triage` (the shipped
built-in offline profile template) returned an error rather than the
profile's raw JSON:

```json
{
  "success": false,
  "data": null,
  "error": {
    "kind": "InvalidArgument",
    "message": "profile.baseImage.sha256.pattern: Profile 'baseImage.sha256' must be a 64-character lowercase hex SHA-256 (got 'REPLACE_ME'). Overlay this profile with a real image hash before use.",
    "diagnosticCode": "None"
  }
}
```

The same error surfaces from `research_profile_resolve` for the same
id. The template ships three `REPLACE_ME` sentinels in `baseImage`
and the validator rejects any non-hex-64 string.

## Where the validation lives

`src/ExHyperV.Core/Research/Profiles/ProfileLoader.cs:40` →
`GetAsync` calls `LoadAsync(stream, cancellationToken)` which
deserialises, migrates, and validates. The validator's
`profile.baseImage.sha256.pattern` check is the first Error-severity
finding for the shipped template and short-circuits on that line.

## The usability tension

Two legitimate user intents point in different directions:

1. **"Show me what a profile looks like."** A first-time user with
   MCP access and the `research_profile_get` tool reasonably expects
   to inspect the template, including its sentinel fields, as a
   reference for authoring an overlay. Today they cannot get the
   bytes out of MCP at all — the validator refuses to return the
   raw structure. They can still open the template at source
   (`research/profiles/windows-binary-triage.profile.json`) but that
   assumes repository access they may not have.
2. **"Prevent fake-looking profiles from being treated as valid."**
   The validator is the gate that stops a `REPLACE_ME`-carrying
   profile from being passed to lab provisioning. Weakening it at
   the `Get` layer would require re-enforcing at every downstream
   call, which is exactly the pattern R-01 through R-08 have been
   closing.

## Why this is not a new ticket

- It is **not a defect**. The current behaviour is intentional —
  `GetAsync` and `ResolveAsync` share the same validation
  invariant, and the error message already tells the caller how to
  fix it ("Overlay this profile with a real image hash before use").
- It is **not a regression**. The behaviour is consistent across
  both the `Get` and `Resolve` paths; the walkthrough prediction
  (that `Get` would return raw bytes) was my prior-turn
  misstatement about the method, not a change in the method.
- Introducing a `research_profile_get_template` or a `strict:false`
  argument would add API surface for a template-only use case that
  the researcher can satisfy equally well by reading the source file
  — and would create exactly the kind of "weakened read path"
  decision #3 explicitly ruled out ("Do not treat tool-list
  visibility as sufficient authorization enforcement" — adding a
  looser read path trades this concern down).

## What to do about it

Recommended future accommodations if a researcher reports friction:

- **Documentation**: add a one-line note in the Research Workbench
  getting-started docs: "built-in profile templates are invalid by
  design; see `research/profiles/*.profile.json` for the shape, and
  author an overlay at `%LOCALAPPDATA%\ExHyperV\Research\profiles\`
  with real baseImage values."
- **Error message**: the current message is already specific. No
  change recommended.

## What I will not do

- I will not add a new tool.
- I will not add a `strict` or `validateOnRead` argument to
  `research_profile_get`.
- I will not weaken `ProfileLoader.GetAsync`'s validation.

## Links

- [HANDOFF.md §12.2](../../../HANDOFF.md) — the walkthrough result row this
  observation annotates.
- [exhyperv-foundation.md](../../enoch-migration/exhyperv-foundation.md)
  — the architectural posture that keeps validation at the Core
  service layer.
