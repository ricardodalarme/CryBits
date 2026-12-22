# ADR-056: Gameplay decode binding is a server adapter (W7-F/W7-H)

**Status:** accepted · 2026-10-24

W5-H delivers the gameplay wire schema, a payload-only event encoder, and a
generated command decoder that validates the frame/payload sequence. The
Protocol layer cannot reference `CryBits.Server`, so ADR-054's "server
`ICommandMessageDecoder` implementation" is delivered as a **server adapter**,
not in Protocol:

- W7-F/W7-H must bind `GeneratedCommandMessageDecoder.TryDecode(...,
  frame.Sequence, ...)` and enforce `payload.sequence == frame.sequence`.
- The adapter must own a session-scoped reverse alias map
  (`EntityHandle`/`EntityKey` -> `WireEntityId`); none exists today.
- Until that adapter lands, `UnboundCommandMessageDecoder` stays registered and
  every gameplay command is rejected; STATUS must not claim the binding is done.
- Use the sequenced decode overload only; the unsequenced one must be removed or
  made obsolete.
- One per-channel sequence authority in a composed server: `SessionFrames`.
  `GameplayEventSender` is payload-only; `FrameSequence` is currently unused in
  `src/` and must either back `SessionFrames` or be deleted before W7-F.
- The `ProtocolSchema.Hash` change from the `Wire*` enum rename is
  collision-avoidance only; ids and enum values are unchanged.
