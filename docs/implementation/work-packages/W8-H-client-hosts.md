# W8-H — Client Host and Offline Host

**Branch:** `feat/w8-h-client-hosts` · **Worktree:** `.slim/worktrees/w8-h-client-hosts`

## Scope

Create `CryBits.Client.Composition`, `CryBits.Client.Host`, and
`CryBits.Offline.Host` (orchestrator scaffolds), plus tests.

W8-G and W7-A must be merged. Do not edit the solution, props, packages, docs,
or other projects.

## Online client host

- Generic host with DI, typed options, logging, and graceful shutdown.
- Composition builds: transport (QUIC), `Client.Runtime`, content client/cache,
  renderer backend, audio, input, Avalonia shell.
- Startup order: load config -> start content cache -> connect -> handshake ->
  download content -> enter world -> show game screen.
- Shutdown order: stop input -> drain runtime -> flush content cache -> close
  transport -> dispose renderer/audio.
- No server, simulation, or persistence references; isolation is asserted.

## Offline host

- Same client stack; instead of QUIC it composes `LoopbackTransport` and an
  embedded `Server.Composition` with SQLite.
- Worlds load from local content bundles; saves go to the local database.
- Offline mode must not require a network listener or credentials.
- The offline host is the parity harness for single-player flows.

## Tests

- Composition resolves every service for online and offline with fakes.
- Startup/shutdown order asserted with fakes.
- Offline loopback session reaches `Active` and can move/attack/save.
- Online host fails fast on missing content service/certificate.
- Closure tests: client assemblies contain no server/simulation/persistence;
  offline contains both by design.
- Shutdown is idempotent and bounded.

## Acceptance

```bash
dotnet build src/CryBits.Client.Host/CryBits.Client.Host.csproj -c Debug --nologo
dotnet build src/CryBits.Offline.Host/CryBits.Offline.Host.csproj -c Debug --nologo
dotnet test tests/CryBits.Client.Tests -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(client): add client composition root`
2. `feat(client): add online host lifecycle`
3. `feat(offline): add offline host with loopback server`

Each body references `Refs: W8-H`.

## Entry conditions from W7/W8 reviews

- `IGameViewportHost` presents through `DrawingContext`; the "native child window" claim needs a top-level handle/origin member or must be narrowed before a native host is built.
- Add the hotbar projection cache invalidation test (a changed `InventoryView` reference must rebuild the snapshot).
- HUD still renders default-font text and themed image placeholders: map the content font atlas and UI atlas into `HudControl`, and register content-driven HUD documents instead of the built-in classic document.
- Construct `AudioEngine` on the game/host thread and marshal activation applies and disposal there; a Generic Host `StopAsync` continuation on a pool thread will throw.
- Content revision switching is a host flow (ADR-042): manifest diff, fetch changed assets by hash, file store, flush on shutdown, offline store. `ContentCache` alone does not switch revisions.
- Pair `ReplicaSynchronizer.SetZone()` with `ClientRuntime.Reset()` so the event-stream gap is observable; drive `GameViewModel.Pump` from the host ticker and lift the toast lifetime into options.
- The offline host composes `Server.Composition` from W7-H; the online host must not reference server/simulation/persistence.
