# W5-H — Gameplay Command and Event Wire Schema

**Branch:** `feat/w5-h-gameplay-schema` · **Worktree:** `.slim/worktrees/w5-h-gameplay-schema`

## Scope

- `protocol/commands.cbs`, `protocol/events.cbs`
- Generated `CryBits.Protocol.Messages` additions (via W5-B)
- `src/CryBits.Protocol/Commands/**` — typed encode/decode registry binding
- `src/CryBits.Client.Runtime/Input/**` — command encoder binding
- tests in `CryBits.Protocol.Tests` and `CryBits.Client.Tests`

W5-B/W5-C and W3-B must be merged. Do not edit other projects, solution, props,
packages, or docs.

## Commands (client -> server, reliable ordered)

Append-only ids above the handshake range (11+). One message per W3-B command:
`MoveCommand`, `AttackCommand`, `UseItemCommand`, `UseHotbarCommand`,
`EquipCommand`, `UnequipCommand`, `DropItemCommand`, `PickupItemCommand`,
`ShopBuyCommand`, `ShopSellCommand`, `ChatCommand`, `WarpCommand`,
`PartyInviteCommand`, `PartyAcceptCommand`, `PartyLeaveCommand`,
`TradeInviteCommand`, `TradeOfferCommand`, `TradeConfirmCommand`,
`TradeCancelCommand`.

Fields: `wire_entity_id (u32) actor`, `u32 sequence`, then the command payload
(slot ids, item ids, targets, text as `fixed_string<256>`, etc.). Enums use the
W3-B numeric values. No handles, no `EntityKey`s from the client.

Rules:

- The server validates ownership, sequence monotonicity, rate, bounds, state,
  and visibility; a client cannot name another actor.
- Unknown message id / malformed payload -> structured decode error (never a
  crash); W7-D counts it and rejects.
- `ChatChannel.System` is never accepted from a client.

## Events (server -> client, reliable ordered)

Typed event messages for facts that are not snapshot state: chat, damage,
death/respawn, experience/level-up, command rejected, item used/equipped/
dropped/picked up, shop purchase/sale, party changed, trade committed.
`wire_entity_id` aliases only; never handles or durable keys.

Rules:

- Events are ordered per session; the server emits them in tick order.
- A rejected command is reported with its sequence and a stable reason code.
- Event payloads are bounded and validated on read.

## Binding

- `ICommandMessageDecoder` implementation from the generated registry.
- `ClientCommandEncoder` maps typed commands to messages and frames them with
  the W5-C codec on the commands channel.
- Server event sender maps typed events to messages and frames them on the
  control/commands channel.
- Composition roots bind the generated decoder/encoder; no hand-written wire
  layout.

## Tests

- Every command/event round-trips through the generated codec.
- Field/sequence/actor validation; wrong actor, zero sequence, oversized text.
- Golden bytes for a representative command and event.
- Unknown/malformed payload is a structured error.
- Encoder -> frame -> decoder -> typed command, and event -> frame -> client.
- Registry ids are append-only and match W3-B enums.

## Acceptance

```bash
dotnet build src/CryBits.Protocol/CryBits.Protocol.csproj -c Debug --nologo
dotnet test tests/CryBits.Protocol.Tests/CryBits.Protocol.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(protocol): add gameplay command schema`
2. `feat(protocol): add gameplay event schema`
3. `feat(protocol): bind generated command and event codecs`
Each body references `Refs: W5-H`.
