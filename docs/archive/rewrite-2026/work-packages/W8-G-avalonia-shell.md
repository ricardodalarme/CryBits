# W8-G — Avalonia Shell, Screens, and HUD

**Branch:** `feat/w8-g-avalonia-shell` · **Worktree:** `.slim/worktrees/w8-g-avalonia-shell`

## Scope

Create `CryBits.UI`, `CryBits.Client.UI`, and the Avalonia app shell
(orchestrator scaffolds projects/solution/packages), plus tests.

W8-C and W8-D must be merged. Do not edit the solution, props, packages, docs,
or other projects.

## Shell

- Avalonia 12 application with screens: Login, Character Select, Game, and
  modal overlays (inventory, shop, party, trade, settings).
- The game viewport is a hosted MonoGame control (or a `Rendering.MonoGame`
  surface) inside the Avalonia visual tree; UI is Avalonia, never MonoGame.
- MVVM with compiled bindings, DI, and typed view models. No string-based
  lookups, no static service locators, no per-frame `PostDraw` mutation.
- Design-time view models for every screen so the previewer works headless.

## Typed HUD

- HUD documents are typed content (`UiDocument` with stable element ids), not
  raw JSON handed to a widget tree.
- HUD elements bind to `Client.Runtime` view state through typed adapters.
- Text uses `CryBits.UI` controls; fonts come from the content font atlas.
- Layout is responsive to window size and DPI; no fixed 800x608 assumptions.
- Accessibility: focus order, labels, contrast-safe defaults, scalable text.

## Screens

- Login: validation, error display, busy state, no password retention.
- Character select: list/create/delete with confirmation and server errors.
- Game: viewport, HUD, chat, error toasts, disconnect/reconnect overlay.
- Overlays are modal where required and release gameplay input focus.

## Tests

- Avalonia.Headless: every screen loads, binds, and renders without exceptions.
- Compiled-binding verification (no reflection binding warnings).
- HUD element resolution by stable id; missing element is a startup error.
- Focus routing: UI focus suppresses gameplay actions; modal traps focus.
- View-model unit tests for validation/error paths.
- Design-time data resolves for every screen.
- No MonoGame types in `Client.UI`/`UI`; no server/protocol/simulation refs.

## Acceptance

```bash
dotnet build src/CryBits.Client.UI/CryBits.Client.UI.csproj -c Debug --nologo
dotnet test tests/CryBits.Client.Tests -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(ui): add typed hud and base controls`
2. `feat(client): add avalonia screens and view models`
3. `feat(client): host the monogame viewport in avalonia`
4. `test(client): add headless screen and focus coverage`

Each body references `Refs: W8-G`.
