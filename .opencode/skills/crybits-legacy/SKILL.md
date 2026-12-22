---
name: crybits-legacy
description: Legacy-only guidance for the pre-rewrite CryBits engine in src/legacy. Use only when a work package explicitly targets legacy code or the SFML-to-MonoGame migration. Never apply these patterns to src/CryBits.*.
license: MIT
---

# CryBits Legacy Engine

`src/legacy/` contains the pre-rewrite engine as `CryBits.Legacy.*`. It is a
behavioral reference and a temporary fallback.

## When to use

Use this skill only when the work package explicitly says `legacy` or targets
`src/legacy/**`. Target work must load `crybits-engine` and `crybits-code`
instead.

## Legacy constraints

- Preserve behavior and public API shape unless the package says otherwise.
- SFML → MonoGame migration work follows `crybits-migration-roadmap` and the
  `monogame-*` skills.
- Legacy projects keep their existing `Build/` output layout until cutover.
- `CryBits.Legacy.*` assembly names must not leak into target projects.
- Never copy legacy patterns into target code: static registries, mutable
  reference components, constructor event subscriptions, host dictionaries for
  party/trade, or packet handlers that mutate the world.

## Mapping to the target

| Legacy | Target |
|---|---|
| `CryBits.Definitions` | `CryBits.Core`, `CryBits.Content` |
| `CryBits.Protocol` | `CryBits.Protocol` (generated) |
| `CryBits.Transport` | `CryBits.Net` |
| `CryBits.Simulation` | `CryBits.Simulation` (rewritten ECS) |
| `CryBits.Host`, `CryBits.Server` | `CryBits.Server*` |
| `CryBits.Persistence` | `CryBits.Persistence*` |
| `CryBits.Client*` | `CryBits.Client.*`, `CryBits.Rendering*`, `CryBits.UI` |
| `CryBits.Editors` | `CryBits.Editors` (Avalonia + Skia) |

The target does not preserve legacy APIs. Behavioral parity is tracked in E10
of `docs/archive/rewrite-2026/WORK-BREAKDOWN.md`.

## Verification

Legacy work still builds the whole solution:

```bash
dotnet build CryBits.slnx -c Debug --nologo
```

Legacy rendering work additionally requires the `monogame-reviewer` audit and
zero residual SFML in the migrated files.
