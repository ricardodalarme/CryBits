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
