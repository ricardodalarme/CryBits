# W2-E — Deterministic Content Bundle Format

**Branch:** `feat/w2-e-content-bundle` · **Worktree:** `.slim/worktrees/w2-e-content-bundle`

## Scope

Create `CryBits.Content.Format` (references `Core`, `Content`) and its tests:

- `src/CryBits.Content.Format/Bundles/**`
- `src/CryBits.Content.Format/Serialization/**`
- `src/CryBits.Content.Format/Hashing/**`
- `src/CryBits.Content.Format/Versioning/**`
- `tests/CryBits.Content.Tests/Format/**`

W2-C must be merged first. Do not edit the solution, props, packages, docs, or
other projects. The orchestrator adds the project, the central
`ZstdSharp.Port` package, and the solution entry before the lane starts.

## Goals

A content bundle is the immutable runtime artifact. Compiling the same authored
content twice must produce byte-identical output. The reader must reject
corruption and incompatible schemas with structured errors, never crashes.

## Format

All integers are little-endian. No timestamps, host names, paths, or
culture-dependent text are written into the bundle.

### Header (fixed)

| Field | Type | Notes |
|---|---|---|
| Magic | u32 | `0x43424E44` (`CBND`) |
| FormatVersion | u16 | `1` |
| Flags | u16 | reserved, must be 0 in v1 |
| SchemaHash | 32 bytes | SHA-256 of the canonical content schema |
| ContentRevision | 16 bytes | UUID |
| SectionCount | u16 | |
| Reserved | u16 | 0 |
| SectionTableOffset | u32 | byte offset from file start |

### Section table

Entries are sorted by `SectionId` ascending. Each entry:

| Field | Type |
|---|---|
| SectionId | u16 |
| SectionVersion | u16 |
| Flags | u32 |
| Offset | u64 |
| CompressedLength | u32 |
| UncompressedLength | u32 |
| ContentHash | 32 bytes |

`ContentHash` is the SHA-256 of the **uncompressed** section payload.

### Section ids

1. Assets
2. Definitions
3. Maps
4. Rules
5. Localization
6. UiDocuments
7. Metadata

Unknown section ids are allowed on read and skipped by consumers that do not
understand them; they still participate in the Merkle root.

### Footer

| Field | Type |
|---|---|
| MerkleRoot | 32 bytes |
| Magic | u32 |

`MerkleRoot` is SHA-256 over the concatenation of each section's 32-byte
`ContentHash` in ascending `SectionId` order.

## Compression

- Sections larger than 4 KiB are compressed with Zstd at a fixed level.
- `Flags` bit 0 indicates compression.
- Compression must be deterministic: same input and level -> identical bytes.
- The reader decompresses into an exact-size buffer and verifies the
  uncompressed hash and length.

## API

```csharp
public enum ContentSectionId : ushort { Assets=1, Definitions=2, Maps=3, Rules=4, Localization=5, UiDocuments=6, Metadata=7 }

public readonly record struct ContentSection(
    ContentSectionId Id, ushort Version, ReadOnlyMemory<byte> Payload, bool Compress);

public sealed class ContentBundle
{
    public ContentRevision Revision { get; }
    public ContentHash SchemaHash { get; }
    public ImmutableArray<ContentSection> Sections { get; }
}

public static class ContentBundleWriter
{
    public static byte[] Write(ContentBundle bundle);
    public static void Write(ContentBundle bundle, IBufferWriter<byte> writer);
    public static void Write(ContentBundle bundle, Stream stream);
}

public static class ContentBundleReader
{
    public static ContentBundleReadResult Read(
        ReadOnlySpan<byte> data, ContentHash expectedSchemaHash);
    public static ContentBundleReadResult Read(
        Stream stream, ContentHash expectedSchemaHash);
}

public readonly record struct ContentBundleReadResult(
    bool Success, ContentBundle? Bundle, ContentBundleError? Error);

public readonly record struct ContentBundleError(
    ContentBundleErrorCode Code, string Message, long? Offset);
```

`ContentBundleErrorCode`: `BadMagic`, `UnsupportedVersion`, `SchemaMismatch`,
`Truncated`, `InvalidSectionTable`, `DuplicateSection`, `HashMismatch`,
`LengthMismatch`, `MerkleMismatch`, `DecompressionFailed`, `TrailingData`.

## Writer rules

- Reject duplicate section ids.
- Reject sections whose payload length exceeds the configured maximum.
- Sort sections by id before writing.
- Compute hashes and Merkle root from uncompressed bytes.
- Write the header, table, payloads, then footer. The section table offset is
  known after the header; payload offsets are computed before writing.
- Deterministic: no timestamps, no random padding, stable buffer growth.

## Reader rules

- Validate magic, version, flags, schema hash, table bounds, section
  uniqueness, offsets, lengths, hashes, decompressed lengths, and Merkle root.
- Reject trailing bytes after the footer.
- Never allocate based on an unvalidated length before checking the remaining
  input size.
- Return structured errors; do not throw for malformed input.
- `expectedSchemaHash` mismatch is an error even if the bundle is otherwise valid.

## Tests

- Round-trip one section, all sections, empty payload, and a 1 MiB payload.
- Byte-identical output for repeated writes of the same bundle.
- Known golden bytes (a small fixed bundle) checked into the test project.
- Corrupt magic, version, schema hash, section table, duplicate id, offset,
  length, payload hash, Merkle root, truncated header/table/payload, trailing
  bytes, and invalid Zstd data -> structured error, no exception.
- Unknown section id is preserved on read and participates in the Merkle root.
- Compression flag and uncompressed length are honored.
- Large-length rejection does not allocate or OOM.

## Acceptance

```bash
dotnet build src/CryBits.Content.Format/CryBits.Content.Format.csproj -c Debug --nologo
dotnet test tests/CryBits.Content.Tests/CryBits.Content.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(content): add deterministic content bundle writer`
2. `feat(content): add validated content bundle reader`
3. `test(content): add bundle corruption and golden-byte coverage`

Each body references `Refs: W2-E`.
