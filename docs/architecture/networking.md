# Networking

## Today

Server and client talk UDP through LiteNetLib, on port 7777 by default. There is **no
encryption, login endpoint or connect token yet**, so passwords cross the network in clear
text: use localhost or a trusted LAN only.

- Sign-up, login and character creation are messages on the control channel.
- Snapshots are sent reliable and ordered, up to 24 KiB. A lost packet delays the next ones.
- A wrong password counts against the name (10 a minute) and the address (30 a minute).
  Sign-up is limited to 10 a minute per address and 30 for the server.

- Messages are numbered in `MessageIds`; the handshake compares a hash of every message and
  engine component, and development builds name the first difference.

The rest of this page is the design being built.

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
  Today's limit is 24 KiB.
- If a client falls too far behind it gets a full view again.
- Private data, such as inventory, goes only to its owner.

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
[Command("rpg.use_item", RateLimit = 5)]
public readonly record struct UseItem(byte Slot);
```

The generator writes the serializer. Reading always checks lengths and ranges, and bad
data closes the connection instead of throwing inside the tick.

## What the server checks

Every command: does this session own the entity, is it too frequent, are the indexes
valid, can the player see the target, is the player alive and free to act. The client
is never trusted for position, damage, money, loot or cooldowns.
