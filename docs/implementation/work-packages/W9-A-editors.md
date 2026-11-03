# W9-A/B/C — Editor Shell, Map Editor, and Content Workflow

**Branch:** `feat/w9-a-editors` · **Worktree:** `.slim/worktrees/w9-a-editors`

## Scope

Create `CryBits.Editors` (Avalonia 12) and its tests (orchestrator scaffolds the
project/solution/packages):

- `src/CryBits.Editors/Shell/**`
- `src/CryBits.Editors/Modules/Maps/**`
- `src/CryBits.Editors/Modules/Definitions/**`
- `src/CryBits.Editors/Modules/Tilesets/**`
- `src/CryBits.Editors/Modules/UiLayout/**`
- `src/CryBits.Editors/Modules/Theme/**`
- `src/CryBits.Editors/Modules/Localization/**`
- `src/CryBits.Editors/Modules/Validation/**`
- `src/CryBits.Editors/Modules/Publish/**`
- `src/CryBits.Editors/Rendering/**`
- `src/CryBits.Editors/Services/**`
- `src/CryBits.Editors/ViewModels/**`
- `tests/CryBits.Editors.Tests/**`

W2-G/W2-H, W8-D (Skia), W8-G (Avalonia UI) must be merged first. Do not edit the
solution, props, packages, docs, or other projects.

## Boundary

`CryBits.Editors` references only:

`Core`, `Content`, `Content.Format`, `Content.Workspace`, `Content.Client`,
`Content.Compiler`, `UI`, `Rendering`, `Rendering.Skia`, `Simulation.Harness`.

It must not reference `Server`, `Protocol`, `Net`, `Simulation`, `Persistence`,
`Client.Runtime`, SFML, Iguina, or MemoryPack.

Editors talk to `Content.Service` over gRPC through `Content.Client`. They never
mutate a live server catalog and never connect as game clients.

## Shell

- Avalonia 12 + Dock.Avalonia + one property grid (`Nox.Avalonia.PropertyGrid`
  or the chosen single provider).
- Modules: Maps, Definitions, Tilesets/Assets, HUD Layout, Theme, Localization,
  Validation, Publish.
- Open a workspace at a base revision; show dirty state, validation summary,
  revision/parent, and audit identity.
- No hardcoded widget-name lookups, no per-frame `PostDraw` mutation, no
  undisposed view models.

## Content workspace

- `ContentWorkspace` loads an immutable base revision plus a change overlay.
- Every edit is a typed command with undo/redo.
- Structural edits: `AddChunk`, `RemoveChunk`, `SetTile`, `SetTileAttribute`,
  `AddNpcPlacement`, `AddSpawn`, `AddWarp`, `AddDefinition`, etc.
- Continuous background validation with cancellation; inline + diagnostics
  panel; navigate-to-source.
- Publish candidate: diff -> validate -> compile -> upload assets -> create
  revision; promote/rollback only through the content service.
- Optimistic concurrency: publish fails on a stale base; map chunks merge at
  chunk granularity; conflicting chunks require manual resolution.

## Map editor

- SkiaSharp canvas via an Avalonia `ICustomDrawOperation`; no SFML, no MonoGame,
  no CPU readback.
- Chunk-virtualized rendering and cached draw lists; invalidate on edit/content
  change.
- Tools: paint/erase tiles on ground/fringe, collision mask, tile attributes,
  spawn points, NPC placements, warps, zone metadata, environment.
- Layers are part of the map model, not a UI-only list.
- Zone authoring creates real `SpawnTile`/spawn attributes, not dead UI state.
- Zoom/pan are Avalonia transforms; preserve `ZoomBorder`-style behavior.
- Preview uses an isolated `Simulation.Harness` world with the draft content.

## Definition/tileset editors

- Forms generated from the content schema; typed reference pickers.
- Tileset/asset import assigns stable `AssetId`; atlas preview, pivots,
  animation frames, usage/dependency view.
- Duplicate tile indices rejected; palette indices validated.
- No filesystem paths as identity; no `Guid.Empty` sentinels.

## HUD/theme/localization

- HUD document is typed and previewed with real `CryBits.UI` Avalonia controls
  and design-time view models; time advances and interaction is supported.
- Theme editor edits Avalonia resource dictionaries/design tokens; live preview.
- Localization editor: per-locale tables, missing-key and placeholder
  validation, fallback preview.
- No Iguina JSON/theme, no string registry, no duplicate `OptionsView` logic.

## Publish flow

```
Draft -> Validate (errors block) -> Build candidate -> Upload missing assets
 -> Store revision (Validated) -> Review diff -> Promote (Live)
 -> ContentAgent preloads/verifies -> Atomic swap -> Clients fetch changes
```

- Failed compile/upload leaves the previous live revision untouched.
- Promotion is audited: who, when, parent, validation report hash.
- Rollback promotes a previous revision; no file surgery.
- Removed definitions are policy-checked; live references block hard removal.

## Tests

- Avalonia.Headless shell/module load; no missing resources.
- Workspace undo/redo, dirty state, validation, stale-base conflict.
- Map canvas: chunk painting, attribute edits, collision, spawns, warps,
  zoom/pan, cached draw invalidation.
- Definition/tileset editors: typed forms, reference pickers, duplicate tile
  rejection.
- HUD preview interaction/time advance; theme preview reload.
- Localization missing-key/placeholder validation.
- Publish/promote/rollback integration against a real content service +
  PostgreSQL (Testcontainers).
- Screenshot tests for representative maps and HUD layouts.
- No server/protocol/net/simulation/persistence references (architecture test).
- No SFML/Iguina/MemoryPack.

## Acceptance

```bash
dotnet build src/CryBits.Editors/CryBits.Editors.csproj -c Debug --nologo
dotnet test tests/CryBits.Editors.Tests/CryBits.Editors.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(editors): add avalonia shell and content workspace`
2. `feat(editors): add skia map editor and tools`
3. `feat(editors): add definition tileset and hud editors`
4. `feat(editors): add validation publish and rollback`

Each body references `Refs: W9-A`, `W9-B`, `W9-C`, `W9-D`, `W9-E`, or `W9-F`.

## Follow-up: map bounds and environment edits (W2-G gap)

W9-B's inspector can show map bounds/zone/environment read-only, but applying
changes needs `SetMapBoundsEdit`/`SetMapEnvironmentEdit`, which do not exist in
`CryBits.Content.Workspace`. `WorkspaceEdit.ApplyTo` is `internal abstract`, so
an editor-side edit type is impossible. A W2-G amendment (or a small content
workspace follow-up) must add both edits before the map module can write them;
until then the inspector is read-only for those fields.
