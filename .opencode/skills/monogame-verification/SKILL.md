---
name: monogame-verification
description: Build-and-verify process used after every CryBits migration work package. Covers dotnet build, residual-SFML grep gates, package/reference hygiene, runtime smoke checks, and review handoff to the monogame-reviewer agent.
license: MIT
---

# MonoGame Migration Verification

Every work package ends with this process. Run it before reporting completion.

## 1. Build

```bash
dotnet build CryBits.slnx -c Debug
```

- Must succeed with **0 errors**. New warnings: acceptable only if pre-existing or in migrated code that the reviewer explicitly flags as worth fixing later; otherwise fix.
- If a project is intentionally mid-phase (SFML still referenced by a later project), build just the migrated project:
```bash
dotnet build src/CryBits.Client.Framework/CryBits.Client.Framework.csproj -c Debug
```

## 2. Residual SFML gates

```bash
grep -rn "SFML" src --include="*.cs" | grep -v obj
grep -rn "Sfml" src --include="*.cs" --include="*.axaml" | grep -v obj
grep -rn "Iguina.Drivers.Sfml" src --include="*.cs"
```

- Every hit must be either (a) in a project not yet scheduled (report it), or (b) eliminated now.
- The following identifiers indicate a migration failure if present in a migrated project: `RenderWindow`, `SFML.Graphics.Texture`, `SFML.Graphics.Sprite`, `SFML.Graphics.Text`, `SfmlRenderer`, `SfmlInputProvider`, `SfmlRenderBlit`, `SFML.Audio.Sound`, `SFML.Audio.Music`.

## 3. Package & csproj hygiene

```bash
grep -n "PackageReference" src/*/*.csproj
```

- No inline `Version=` anywhere (central package management). Use `Directory.Packages.props`.
- `Iguina.Drivers.Sfml` and all `SFML.*` references removed from migrated `.csproj`s.
- MonoGame packages present and versions consistent across projects.

## 4. Runtime smoke check (when a runnable entry point exists)

```bash
# Client launcher (game): verify it reaches the window/logo without crashing for ~5s.
dotnet run --project src/CryBits.Client.Launcher -c Debug
# Editors: launch, confirm the Map Editor window opens and renders a map preview.
dotnet run --project src/CryBits.Editors -c Debug
```
Abort criteria: immediate exception, black screen with no draw after first frames, or a `GraphicsDeviceStatus.NotReset` loop (only acceptable pre-first-frame). Note that headless/CI may need a display; if so, note it and rely on build + review.

## 5. API misuse scan (quick)

- `SpriteBatch.Begin` without a matching `End` in the same scope -> fail.
- `Texture2D.FromFile` called inside `Update`/`Draw` every frame -> warn (must be cached/loaded once, e.g. in `LoadContent` or lazily once device is ready).
- `RenderTarget2D` set without restoring `GraphicsDevice.SetRenderTarget(null)` -> fail.
- `Keyboard.GetState()`/`Mouse.GetState()` used inside an editor-hosted game -> warn (Avalonia input required, see `monogame-input`).
- `CharacterSize`, `TextAlign` (SFML `Text`), or `.GetLocalBounds()` (SFML) references -> fail (must use FontStashSharp `MeasureString` / `DrawString`).

## 6. Handoff to reviewer

Report to the orchestrator:
- Files changed (list)
- Build result (log tail)
- Grep counts (SFML residual)
- Anything the `monogame-reviewer` agent must double-check
- Blockers this package has that are pending upstream phases (e.g. `Game1`/`Launcher` not yet wired).