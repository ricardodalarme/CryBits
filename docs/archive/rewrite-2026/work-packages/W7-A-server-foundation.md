# W7-A/B/C — Server Composition, Sessions, and Auth

**Branch:** `feat/w7-a-server-foundation` · **Worktree:** `.slim/worktrees/w7-a-server-foundation`

## Scope

Create `CryBits.Server`, `CryBits.Server.Composition`, and
`CryBits.Server.Host` (orchestrator scaffolds projects/solution/packages), plus
tests:

- `src/CryBits.Server/Options/**`
- `src/CryBits.Server/Sessions/**`
- `src/CryBits.Server/Auth/**`
- `src/CryBits.Server/Characters/**`
- `src/CryBits.Server/Composition/**` (composition project)
- `src/CryBits.Server.Host/**`
- `tests/CryBits.Server.Tests/Sessions/**`
- `tests/CryBits.Server.Tests/Auth/**`

W6-B, W5-F, W2-H must be merged first. Do not edit the solution, props,
packages, docs, or other projects.

## W7-A — Composition and host

### Typed options

```csharp
public sealed class ServerOptions
{
    public int TickRate { get; init; } = 30;
    public int SnapshotRate { get; init; } = 30;
    public int MaxSessions { get; init; } = 1000;
    public int InterestRadiusChunks { get; init; } = 2;
    public int SessionInboxCapacity { get; init; } = 256;
    public int ShutdownTimeoutSeconds { get; init; } = 30;
    public string ContentServiceEndpoint { get; init; } = "";
    public string ConnectionString { get; init; } = "";
    public QuicServerOptions Quic { get; init; } = new();
    public PersistenceOptions Persistence { get; init; } = new();
}
```

- Bound from configuration, validated at startup with a custom
  `IValidateOptions<ServerOptions>`.
- No static `ServerContext`, no mutable globals, no `Globals.Config`.
- Secrets come from configuration/environment, never hardcoded.

### Runtime graph

`ServerRuntime` owns:

- `ITransport` (QUIC), `SessionManager`, `WorldRuntime`,
  `SnapshotService`, `PersistenceWorker`, `ContentAgent`, `AdminService`.
- `Server.Composition` builds the dedicated graph; `Offline.Host` builds the
  same graph with `LoopbackTransport` and SQLite.
- No product `InternalsVisibleTo`. Composition roots reference all layers.

### Host

- `Server.Host` is a generic host with DI, typed options, logging,
  OpenTelemetry, health checks, and graceful shutdown.
- Shutdown order: stop accepting sessions -> stop command ingress -> drain
  character snapshots -> stop zones -> stop transport -> dispose persistence.
- Health endpoints: `/health`, `/metrics`; admin commands only through the
  command API, never direct world mutation.
- `--migrate` runs migrations explicitly; production startup does not auto-migrate.

## W7-B — Session actors

State machine:

```
Connecting -> Authenticating -> Authenticated -> SelectingCharacter
 -> LoadingContent -> EnteringZone -> Active -> Draining -> Closed
```

- `SessionId` is a stable UUID/ulong; `SessionActor` owns its state.
- A bounded `Channel<SessionMessage>` is the only network ingress. Transport
  callbacks enqueue immutable messages; they never mutate the world, database,
  or content catalog.
- The actor processes messages at the tick boundary (or off-tick for
  auth/content work), never in the transport callback.
- `ObserverState`: zone, visible chunks, alias table (`WireEntityId` <->
  `EntityHandle`/`EntityKey`), last acked snapshot/input, RTT/jitter, bandwidth.
- `Draining`: stop accepting commands, flush character snapshot, release
  aliases/reservations, leave party/cancel trade, then `Closed`.
- `OnDisconnected` fires exactly once; explicit disconnect does not suppress it.
- Timeouts use an injected `IServerClock` so tests are deterministic.
- Duplicate/invalid transitions produce a protocol error and close once.

## W7-C — Auth and character lifecycle

- `IAuthenticationService` with Argon2id (`Konscious.Security.Cryptography`
  or `Isopoh.Cryptography.Argon2`), rehash-on-login when parameters change.
- Account status/ban checks before session acceptance.
- `ICharacterService`: list by account, create, select, load state, save
  snapshot. All async and off-tick.
- `CharacterStateMapper`: the single mapper between `CharacterState`
  (persistence), spawn request (simulation), and snapshot (simulation). No
  duplicate field-by-field mappers.
- Required character components are validated before spawn; missing state is an
  invariant failure, not a silent skip.
- Party membership is restored from `IPartyRepository`; trade is cancelled on
  disconnect.
- The client cannot enter the world before content is ready and the zone has a
  baseline.

## Tests

- Options validation rejects invalid tick/snapshot rates, empty connection
  strings, negative capacities.
- Composition resolves the full graph with fakes; no static state.
- Shutdown order is asserted with fakes.
- Every session transition valid/invalid; duplicate disconnect; timeout.
- Inbox backpressure and no world mutation from callbacks.
- Auth: valid/invalid credentials, disabled account, rehash-on-login.
- Character: list/create/select/load, missing required state fails loudly,
  party restore, trade cancel, disconnect during load.
- No repository call on the tick thread (fake repository asserts thread).
- No `InternalsVisibleTo`; architecture test passes.

## Acceptance

```bash
dotnet build src/CryBits.Server.Host/CryBits.Server.Host.csproj -c Debug --nologo
dotnet test tests/CryBits.Server.Tests/CryBits.Server.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(server): add typed options and composition root`
2. `feat(server): add session actor state machine`
3. `feat(server): add auth and character lifecycle`
4. `feat(server): add host health shutdown and admin`

Each body references `Refs: W7-A`, `W7-B`, or `W7-C`.

## Peer rejection handling

- A peer `ProtocolError` is terminal. Map it through
  `ProtocolRejection.FromMessage`, record the reason once, and close the
  session without replying.
- Never log the peer-supplied `Detail` verbatim. Log the numeric code and a
  bounded, sanitized snippet.
- Branch on `HandshakeStep.Action`; `Error != null` does not by itself mean
  "closed without sending". A refusal is sent, then the session closes.
- A local guard misuse (`RequestSnapshot`/`RequestCommand` before the session
  is ready) is a local invariant failure, not a peer protocol error.
