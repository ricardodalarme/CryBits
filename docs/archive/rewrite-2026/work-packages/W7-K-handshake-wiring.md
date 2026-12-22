# W7-K — Server Connection Handshake Wiring

**Branch:** `feat/w7-k-handshake-wiring` · **Worktree:** `.slim/worktrees/w7-k-handshake-wiring`

## Why

The client handshake is implemented (W8-H `LiveClientSession`: hello, auth,
character select, zone ready) but the server never decodes those messages on the
wire. W7-A built the machines and W7-D built the ingress, yet no producer feeds
`ClientHelloReceived`/`AuthenticationStarted`/`AuthenticationSucceeded`/
`AuthenticationFailed`/`CharacterSelected`/`ZoneReadyReceived`, and
`ServerHandshake` is never instantiated in composition. Online play therefore
cannot reach `Active`; only the offline host (in-process bootstrap) works.

## Scope

- `src/CryBits.Server/Sessions/**` (handshake/activation seam)
- `src/CryBits.Server/Ingress/**` (pre-Active message routing)
- `src/CryBits.Server.Composition/**` (handshake/auth wiring)
- `tests/CryBits.Server.Tests/{Sessions,Integration}/**`

## Requirements

1. Route the generated handshake messages from a Connecting session through
   `ServerHandshake` (one lane, framed) before the session actor is Active:
   `ClientHello` → `ServerHello` (+ version/schema checks), `Authenticate` →
   `AuthResult` (Argon2id, reused W7-C service), `SelectCharacter` → character
   load/bind, `ZoneReady` → content-ready + baseline gate.
2. Every rejection uses `HandshakeStep.Action`/`CloseAfterSend` and a framed
   `ProtocolError`; never branch on `Error != null`.
3. Enforce the handshake deadline via `IServerClock` and close exactly once.
4. `SessionActor` transitions only on decoded facts; no world mutation from
   callbacks (ADR-051).
5. **Character spawn producer.** Nothing applies `CharacterSpawnRequest` /
   `PlayerSpawnComponents` to a zone world today; W7-J tests spawn the entity
   themselves. W7-K must materialize the selected character in the zone on
   `ZoneReady` (components, position, class stats, party restore), bind it to
   the persistence boundary, and return the handle to the session actor.
6. Tests: full online handshake over the in-memory/loopback channel to
   `Active`, bad credentials/version rejects, timeout, duplicate hello,
   character-select with missing state, zone-ready before content, and a
   spawned character that can move/attack and be saved.

## Acceptance

```bash
dotnet build src/CryBits.Server/CryBits.Server.csproj -c Debug --nologo
dotnet test tests/CryBits.Server.Tests -c Debug --nologo
./eng/gates.sh
```

## Commits

1. `feat(server): route handshake messages to the machines`
2. `feat(server): wire authentication and character selection`
3. `test(server): add online handshake coverage`

Each body references `Refs: W7-K`.
