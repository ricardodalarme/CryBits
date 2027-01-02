---
name: building-networking
description: Builds CryBits client-server communication, covering message contracts, LiteNetLib over UDP, encryption, connect tokens, snapshots, interest, prediction traffic and hostile input. Use when changing src/CryBits.Networking, contract generation, snapshots or packet handling.
---

# Building networking

Read `website/src/content/docs/architecture/networking.md`, ADR-063 and ADR-066, and ADR-075 when working on
snapshots.

## Rules

1. Network threads only put immutable messages in bounded queues. A full queue has a defined
   answer: drop, merge or disconnect.
2. `LiteNetLib` appears only in the networking project, behind the transport interface.
3. Every read checks length and range before allocating. Bad data closes that connection and
   never throws inside the tick.
4. The client is never trusted for position, damage, money, loot or cooldowns.
5. Choose the channel by what loss means: commands reliable, movement and snapshots
   unreliable, content throttled.
6. A snapshot differs from what the client confirmed. Private data goes only to its owner.
7. A message is a `[Message]` record struct in `Messages/`, with a number in `MessageIds` and a
   line in `MessageRegistry`. Never reuse a number.

## Security

- Passwords travel only over TLS to the login endpoint. Never log passwords, tokens or keys.
- Game packets use an authenticated cipher from .NET. Never invent one, and never reuse a
  nonce with the same key.
- Tokens are short-lived and work once. Limit sign-up, login and commands.
- A change to login, tokens or encryption needs a second review that only looks for attacks.

## Prove it

- Round trip, golden bytes and random bytes for every message.
- Two clients and a server with 100 ms delay, 5% loss, reordering and duplicates end in the
  same state. Use LiteNetLib's network simulation or a test transport, with a fixed seed.
- Report bytes per second per player next to the budget.
