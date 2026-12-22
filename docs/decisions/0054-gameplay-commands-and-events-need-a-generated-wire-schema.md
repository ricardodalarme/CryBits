# ADR-054: Gameplay commands and events need a generated wire schema

**Status:** accepted · 2026-10-24

> Superseded by ADR-066. Still describes the code until the matching ticket lands.

`protocol/*.cbs` currently declares only handshake/auth/readiness messages.
There is no gameplay command or event message, so W7-D's ingress uses an
`ICommandMessageDecoder` port and the composition root cannot bind a real
decoder. This must be closed before client prediction/replication consumes the
server (W8-C/W7-F).

W5-H adds `protocol/commands.cbs` and `protocol/events.cbs` (append-only ids
above the handshake range), generates messages/serializers via W5-B, and binds:
- client: `ClientCommandEncoder` (typed command -> framed message);
- server: `ICommandMessageDecoder` implementation from the generated registry;
- server events: typed event messages for chat/damage/death/level-up/shop/
  party/trade facts (snapshot state stays in W5-D).

Command messages carry the actor's session-scoped `WireEntityId` and the
monotonic command `Sequence`; the server validates ownership/sequence/rate in
W7-D ingress. Event messages are reliable and ordered.
