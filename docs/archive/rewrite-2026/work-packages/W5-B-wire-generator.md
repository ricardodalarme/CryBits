# W5-B — Roslyn Wire-Message Generator

**Branch:** `feat/w5-b-wire-generator` · **Worktree:** `.slim/worktrees/w5-b-wire-generator`

## Scope

Work in the pre-created `CryBits.CodeGen` project (netstandard2.0, Roslyn 5.9):

- `src/CryBits.CodeGen/**`
- `tests/CryBits.CodeGen.Tests/**`

W5-A must be merged first. Do not edit the solution, props, packages, docs, or
other projects. The orchestrator creates the test project and solution entry
before the lane starts.

## Purpose

Read `.cbs` files (AdditionalFiles), validate them, and emit C# wire payload
types, stable message IDs, serializers, and a dispatch table. Framing,
handshake, channels, and snapshot application are W5-C/W5-D, not this package.

## Generator shape

- `[Generator(LanguageNames.CSharp)] public sealed class ProtocolGenerator : IIncrementalGenerator`.
- Additional files ending in `.cbs`; parse with `SchemaParser`, validate with
  `SchemaValidator`.
- Report schema diagnostics through the generator context.
- Emit one deterministic generated file (or one per schema, sorted by path).
- Generated source must be stable across builds and machines.
- No reflection at runtime. No `MemoryPack`. No serialization attributes on the
  input model.

## Supported declarations in this package

- `enum`: emit a C# enum with the smallest explicit underlying type
  (`byte` for max <= 255, `ushort` for <= 65535, otherwise `int`).
- `struct`: emit a `readonly struct` with `WriteTo` and `ReadFrom`/`ReadFromCore`
  so it can be embedded by value in messages and other structs.
- `message`: emit a payload type and codec.
- `component`, `command`, `event`: not emitted by this package. Emit an info
  diagnostic `CBG100` and skip; they are handled by later generators. Do not
  silently drop them.
- Duplicate wire ids are `CBG002` only when both declarations are messages; a
  collision involving a command or event is `CBG001` so it is never dropped.

## Generated types

For a message `ClientHello (id = 1, channel = control)`:

```csharp
namespace CryBits.Protocol.Messages;

public readonly struct ClientHello
{
    public ushort ProtocolMajor { get; }
    public ushort ProtocolMinor { get; }
    public ContentHash SchemaHash { get; } // hash32 schema_hash
    public Guid ContentRevision { get; }   // uuid content_revision
    // ...
    public ClientHello(/* fields */);
    public void WriteTo(IBufferWriter<byte> writer);
    public static ClientHello ReadFrom(ReadOnlySpan<byte> payload);
}

public static class MessageIds
{
    public const ushort ClientHello = 1;
}

public static class ProtocolSchema
{
    public static readonly ContentHash Hash = ContentHash.Parse("<sha256 hex>");
}
```

Naming: field `protocol_major` -> property `ProtocolMajor`; message names keep
their PascalCase from the schema.

## Wire type mapping

| Schema | C# |
|---|---|
| `u8/u16/u32/u64` | `byte/ushort/uint/ulong` |
| `i8/i16/i32/i64` | `sbyte/short/int/long` |
| `bool` | `bool` (1 byte) |
| `uuid`, `content_id<T>` | `Guid` (16 bytes) |
| `hash32` | `ContentHash` (32 bytes, SHA-256 identity; not a `uuid`) |
| `string` | u32 byte length + UTF-8 |
| `bytes` | u32 length + bytes, `ReadOnlyMemory<byte>`/`ReadOnlySpan<byte>` |
| `fixed_string<N>` | u16 byte length + UTF-8, max N |
| `array<T,N>` | N elements, no length prefix |
| `optional<T>` | 1 presence byte + value |
| enum | its generated enum type |
| struct | its generated `readonly struct`, embedded by value |
| `asset_id` | `Guid` for now |

All integers little-endian. `Guid` is written as 16 bytes in .NET's standard
layout. Strings are rejected in components (not emitted here). Unknown fields
are not possible in a hand-written payload; generated readers must validate
length and fail with a structured `ProtocolDecodeException` (or
`TryRead` returning false) rather than over-read.

## Serializer rules

- `WriteTo(IBufferWriter<byte>)` writes fields in ascending field id.
- `ReadFrom(ReadOnlySpan<byte>)` reads the same order and validates bounds.
- `optional<T>` writes 0/1 then the value.
- `array<T,N>` writes exactly N elements.
- Strings/fixed strings use UTF-8; fixed strings reject payloads longer than N
  on read and truncate? **Reject** on read; the writer must have produced a
  valid value.
- No allocation for primitive-only messages; strings/bytes allocate only the
  result.
- Use `System.Buffers.Binary.BinaryPrimitives`.

## Registry / dispatch

Generate:

```csharp
public static class MessageRegistry
{
    public static bool TryGetSize(ushort messageId, out int size); // if fixed
    public static void Write(ushort messageId, object message, IBufferWriter<byte> writer);
    public static bool TryRead(ushort messageId, ReadOnlySpan<byte> payload, out object message);
}
```

Object boxing is acceptable for the registry; typed path is the generated
`WriteTo`/`ReadFrom`. A later package can add a generic dispatcher.

`TryGetSize` is intentionally omitted: the wire payload itself does not carry a
length prefix and message payloads are variable-length. Framing (W5-C) carries
the payload length, so a registry size query would either be wrong or force an
encode just to measure. Callers that need the size run `WriteTo` into an
`IBufferWriter<byte>`; framing uses the written length.

## Diagnostics

Stable codes:

- `CBG001` invalid schema (forward parser diagnostics)
- `CBG002` duplicate message id across schemas
- `CBG003` unsupported schema type for wire
- `CBG004` message id out of range (1..65535)
- `CBG100` declaration kind not emitted by this generator

## Tests

Create `tests/CryBits.CodeGen.Tests` (orchestrator scaffolds it):

- Run the generator in-memory with `CSharpGeneratorDriver` over a small `.cbs`.
- Assert generated source contains the expected types/ids/hash and is stable
  across two runs.
- Compile the generated source with `CSharpCompilation` and assert no errors.
- Round-trip every supported field shape through `WriteTo`/`ReadFrom`.
- Reject truncated input, oversized fixed strings, invalid UTF-8, and bad enum
  values.
- Diagnostics: duplicate IDs across files, unsupported declaration kind,
  invalid schema.
- Schema hash equals SHA-256 of `SchemaCanonicalizer.Canonicalize`.
- Golden generated source for one small schema and one struct-bearing schema
  (checked in as a string or file).

## Acceptance

```bash
dotnet build src/CryBits.CodeGen/CryBits.CodeGen.csproj -c Debug --nologo
dotnet test tests/CryBits.CodeGen.Tests/CryBits.CodeGen.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(protocol): add incremental wire generator skeleton`
2. `feat(protocol): emit message types and schema hash`
3. `feat(protocol): emit message codecs and registry`
4. `test(protocol): add generator compilation and round-trip coverage`

Each body references `Refs: W5-B`.
