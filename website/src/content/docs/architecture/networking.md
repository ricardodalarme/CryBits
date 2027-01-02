---
title: "Networking"
---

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
([ADR-082](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0082-accounts-and-characters-are-created-on-the-server.md)).

The login endpoint may run inside the server program. It is separate because
passwords belong on TLS and game traffic belongs on UDP.

LiteNetLib does not encrypt. Every game packet is encrypted and authenticated with
keys from the token, one key per direction, a counter as nonce and a replay window.
This design needs a security review before a public server uses it. See
[ADR-063](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0063-udp-through-litenetlib-is-the-default-transport.md) and the
full design with the threat table in [Security](/architecture/security/).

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
- A snapshot fits one packet ([ADR-075](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0075-snapshots-fit-one-packet-and-are-prioritised.md)).
- If a client falls too far behind it gets a full view again.
- Private data, such as inventory, goes only to its owner.
- What a component sends is declared with the component
  ([modules](/architecture/modules/)); neither the server nor the client names it anywhere else. A lost packet of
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
([ADR-066](https://github.com/ricardodalarme/CryBits/blob/main/docs/decisions/0066-contracts-are-declared-once-in-c.md)):

```csharp
[Command("rpg.use_item", PerSecond = 5)]
public readonly partial record struct UseItem(int InventorySlot);
```

The generator writes the serializer. Reading always checks lengths and ranges, and bad
data closes the connection instead of throwing inside the tick.

## What the server checks

Every command: does this session own the entity, is it too frequent, are the indexes
valid, can the player see the target, is the player alive and free to act. The client
is never trusted for position, damage, money, loot or cooldowns.
