# Networking

## Today

Server and client talk UDP through LiteNetLib, on port 7777 by default.

- Sign-up, login and password recovery go to the TLS login endpoint, which answers with a connect
  token. Game packets are encrypted and authenticated with keys from that token.
- Snapshots are unreliable and sequenced and fit one packet (1,100 bytes by default). Full views
  (keyframes) are reliable.
- Messages are numbered in `MessageIds`; the handshake compares a hash of every message and
  engine component, and development builds name the first difference.

The rest of this page is the design. Where it differs from the code, the roadmap says so.

## Connecting

```mermaid
sequenceDiagram
    participant C as Client
    participant L as Login endpoint, TLS
    participant G as Game server, UDP
    opt new player
        C->>L: sign up
    end
    C->>L: name and password
    L->>L: check password hash, rate limit
    L-->>C: connect token (with root keys), game address
    C->>G: connect with token
    G->>G: token valid, unused, not expired?
    G-->>C: accepted
    C->>G: contract hash, content revision
    alt different build
        G-->>C: update required
    else content missing
        G-->>C: missing content files
    end
    C->>G: create or choose character, ready
    G-->>C: full view of the map
```

Sign-up and password recovery also use the login endpoint
([ADR-082](../decisions/0082-accounts-and-characters-are-created-on-the-server.md)).

The login endpoint may run inside the server program. It is separate because
passwords belong on TLS and game traffic belongs on UDP.

LiteNetLib does not encrypt. Every game packet is encrypted and authenticated with
keys from the token, one key per direction, a counter as nonce and a replay window.
This design needs a security review before a public server uses it. See
[ADR-063](../decisions/0063-udp-through-litenetlib-is-the-default-transport.md) and the
full design with the threat table in [Security](security.md).

## Channels

| Channel | Delivery | Carries |
|---|---|---|
| Control | reliable, ordered | session, chat, trade, important events |
| Commands | reliable, ordered | player actions |
| Movement | unreliable, recent inputs repeated | walking |
| Snapshots | unreliable, newest wins | world changes |
| Bulk | reliable, throttled | content files, first map view |

Repeating the last few movement inputs in each packet means one lost packet costs
nothing and never blocks later ones.

## Snapshots

```mermaid
flowchart LR
    changed["Changed entities"] --> see["Visible to<br/>this player?"]
    see --> prio["Order by priority<br/>self, target, near, far"]
    prio --> fit["Fill one packet"]
    fit --> send["Send"]
    fit -->|did not fit| wait["Priority grows,<br/>goes next time"]
    wait --> prio
    ack["Client ack"] --> base["Move baseline"] --> changed
```

- The server sends differences from what the client confirmed, so a lost packet heals
  itself.
- A snapshot fits one packet ([ADR-075](../decisions/0075-snapshots-fit-one-packet-and-are-prioritised.md)).
- If a client falls too far behind it gets a full view again.
- Private data, such as inventory, goes only to its owner.
- What a component sends is declared with the component
  ([modules](modules.md)); neither the server nor the client names it anywhere else. A lost packet of
  a component sent in parts heals too: the server sends again every part the client has not confirmed.

## Movement feels instant

```mermaid
sequenceDiagram
    participant P as Player
    participant C as Client
    participant S as Server
    P->>C: press right
    C->>C: move now, remember input 42
    C->>S: input 42
    S->>S: same movement rules
    S-->>C: position, processed 42
    C->>C: drop 42, replay newer inputs
    Note over C: Positions differ only if something blocked the move
```

Client and server run the same movement kernel, with one input per tick. The server uses at
most one input per tick. If one is late it repeats the last for a moment, then stops. The
owner receives their exact position; others receive a rounded one. Other players are drawn slightly in
the past, between two snapshots.

## Contracts

Messages are C# types with attributes
([ADR-066](../decisions/0066-contracts-are-declared-once-in-c.md)):

```csharp
[Command("rpg.use_item", PerSecond = 5)]
public readonly partial record struct UseItem(int InventorySlot);
```

The generator writes the serializer. Reading always checks lengths and ranges, and bad
data closes the connection instead of throwing inside the tick.

### Codec benchmark

`benchmarks/CryBits.Benchmarks/Micro/MessageBenchmarks.cs` compares the generated C#
codec with the code the deleted schema-language emitter produced before the messages
moved to C# (`d3ab6ce9`). Run it in Release:

```bash
dotnet run -c Release --project benchmarks/CryBits.Benchmarks -- --micro --filter '*MessageBenchmarks*' --job short
```

Measured on an Apple M5 (arm64), 16 GiB, macOS 27.2.1, .NET 11.0.1, BenchmarkDotNet
0.16.0-preview.2 with `MemoryDiagnoser`. Results below are the `InProcess` job; the extra
`ShortRun` job had noisy timings. Payload sizes are the encoded bytes for the sample
values (`Move`: heading 17, mode Run; `Chat`: 59-byte message, 6-byte target;
`AuthResult`: account id, 8 characters named `Hero0`..`Hero7`, error code 0).

| Message | Codec | Payload bytes | Encode (ns) | Decode (ns) | Decode allocated |
|---|---|---:|---:|---:|---:|
| Move | old | 10 | 4.71 | 2.90 | 0 B |
| Move | new | 13 | 4.87 | 4.15 | 0 B |
| Chat | old | 78 | 25.03 | 38.89 | 184 B |
| Chat | new | 81 | 24.67 | 30.90 | 184 B |
| AuthResult | old | 362 | 76.17 | 124.45 | 256 B |
| AuthResult | new | 348 | 95.12 | 123.65 | 696 B |

The new layout saves bytes where it matters for large messages: variable-length lists
carry a 16-bit count and strings a 16-bit length, so an 8-character list is 14 bytes
smaller than the old fixed 8-slot array. Small messages grow by 3 bytes because shared
contract enums have an `int` underlying type where the old schema narrowed to `byte`.
Decode of a simple message is 1.3 ns slower because `WireContract.TryRead` includes the
failed-read and trailing-byte checks and guards constructors; string-bearing decodes are
faster. List decode allocates more because the new list is a dynamic `ImmutableArray`
instead of an old fixed-size array the JIT could keep on the stack; this is the first
candidate if a later benchmark budget needs it.

## What the server checks

Every command: does this session own the entity, is it too frequent, are the indexes
valid, can the player see the target, is the player alive and free to act. The client
is never trusted for position, damage, money, loot or cooldowns.
