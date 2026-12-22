# ADR-066: Contracts are declared once, in C#

**Status:** accepted · 2026-12-22

**Replaces:** ADR-007, ADR-034, ADR-054

Components, commands, events and wire messages are C# types with attributes. One
incremental generator emits serializers, registration and metadata. The `.cbs`
language is removed.

**Why.** 481 lines of schema are supported by about 7,600 lines of parser and
generator, and the result still needs hand-written codecs and mirrored enums.

**Consequences.** Contract types carry engine attributes only, never those of a
third-party serializer. Golden-byte tests move to the new generator before the
old one is deleted.
