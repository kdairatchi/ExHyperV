# Domain Docs

How the engineering skills should consume this repo's domain documentation when
exploring the codebase.

## Before exploring, read these

- **`GLOSSARY.md`** at the repo root
- **`docs/adr/`**: read ADRs that touch the area you're about to work in

If any of these files don't exist, **proceed silently**. Don't flag their
absence; don't suggest creating them upfront. The `/domain-modeling` skill
(reached via `/grill-with-docs` and `/improve-codebase-architecture`) creates
them lazily when terms or decisions actually get resolved.

## File structure (single-context)

```
/
├── GLOSSARY.md
├── docs/adr/
│   ├── 0001-<decision>.md
│   └── 0002-<decision>.md
└── src/
    ├── ExHyperV.Core/
    ├── ExHyperV.App/
    ├── ExHyperV.Server/
    ├── ExHyperV.Mcp/
    └── ExHyperV.WoW/
```

The .NET solution under `src/` is one product. The `website/` tree is a doc
site, not a separate bounded context — avoid splitting the glossary across the
two unless a real terminology clash emerges.

## Use the glossary's vocabulary

When your output names a domain concept (in an issue title, a refactor
proposal, a hypothesis, a test name), use the term as defined in
`GLOSSARY.md`. Don't drift to synonyms the glossary explicitly avoids.

If the concept you need isn't in the glossary yet, that's a signal: either
you're inventing language the project doesn't use (reconsider) or there's a
real gap (note it for `/domain-modeling`).

## Flag ADR conflicts

If your output contradicts an existing ADR, surface it explicitly rather than
silently overriding:

> _Contradicts ADR-0007 (<title>), but worth reopening because…_

## Repo-specific constraints to remember

These live in `AGENTS.md`; treat them as higher-priority than anything a
generic skill would propose:

- `ExHyperV.App` page layer must reach `Core` only through `Backend/`.
- UI strings and `*.resx` files forbid `;`, `；`, and `·`, and must keep
  zh/en keys symmetric (checked by `AppStructureTests`).
- `Assets/Styles.xaml`, `Contracts/`, i18n, and `ExHyperV.WoW` changes must keep
  `Tokens.json` in sync and pass `Generator --check`,
  `node website/scripts/sync-exhyperv-wow.mjs --check`, and
  `npm --prefix src/ExHyperV.WoW test`.
