---
name: crybits-migration-roadmap
description: Legacy-only roadmap for the pre-rewrite SFML-to-MonoGame migration in src/legacy. Superseded by the target engine program in docs/implementation. Load only for work on src/legacy/**.
license: MIT
---

# Legacy SFML → MonoGame Migration Roadmap

> **Superseded for target work.** The canonical direction is
> `docs/implementation/target-architecture.md`, `AGENTS.md`, and the
> `crybits-engine` / `crybits-lane` / `crybits-code` skills. This document is
> only for `src/legacy/**`.

## Scope

The legacy engine in `src/legacy/` still uses SFML, Iguina, MemoryPack,
linq2db, and LiteNetLib. It remains buildable as a reference and fallback. Any
further SFML→MonoGame work is legacy-only and must not introduce those
dependencies into `src/CryBits.*`.

## Legacy phases

1. `CryBits.Legacy.Definitions`, `Protocol`, `Transport`, `Persistence`,
   `Simulation`, `Host`, `Server` — no SFML; verify only.
2. `CryBits.Legacy.Client.Framework` — assets, audio, fonts, Iguina driver.
3. `CryBits.Legacy.Client` — rendering, input, UI, game loop.
4. `CryBits.Legacy.Client.Launcher` — host loop.
5. `CryBits.Legacy.Editors` — Avalonia hosted rendering.
6. Hardening and verification.

Use the `monogame-*`, `fontstashsharp`, `avalonia-monogame-editors`, and
`iguina-monogame` skills for legacy rendering work. They are not guidance for
the target engine.

## Legacy definition of done

- `dotnet build CryBits.slnx -c Debug` succeeds.
- No SFML remains in the files the package migrated.
- `monogame-reviewer` reports no blockers.
- No target project was modified.
