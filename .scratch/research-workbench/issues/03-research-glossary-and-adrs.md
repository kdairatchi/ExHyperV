# 03 — Research glossary and lifted ADRs (T3)

Status: ready-for-agent
Type: task
Slice: 1a
Original ID: T3
Blocked by:
Size: XS

## Outcome

Create (or extend) a root `GLOSSARY.md` with the research-workbench terms,
and promote the six ADRs in `.scratch/research-workbench/decisions.md` into
`docs/adr/` as their own numbered files. Keep `decisions.md` as an index
pointing back.

## Files to touch

- `GLOSSARY.md` at repo root (new) — terms: Profile, ResolvedProfile,
  Isolation Mode, Base Image, Lab, Lab Plan, Run, Run ID, Evidence Bundle,
  Manifest, Scope Record, Taxonomy Link, Claim Type, Adapter Side,
  Confirmation Token.
- `docs/adr/0001-issue-tracker-is-local-markdown.md`
- `docs/adr/0002-research-interfaces-under-research-abstractions.md`
- `docs/adr/0003-profile-validation-hand-rolled.md`
- `docs/adr/0004-base-image-is-researcher-supplied.md`
- `docs/adr/0005-slice-split-at-vm-boundary.md`
- `docs/adr/0006-mcp-tools-follow-existing-pattern.md`

Each ADR file carries: `# ADR-NNNN: <title>`, `Status:`, `Date:`, `Context`,
`Decision`, `Consequences`.

## Test expectations

None (docs only). Confirm `AppStructureTests` still passes (no resx or
Styles.xaml touched).

## Notes

- Keep every glossary entry one-to-two sentences. No footnotes.
- Lift text verbatim from `decisions.md` on first pass. Edit for tone later.
