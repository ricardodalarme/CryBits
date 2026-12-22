# W1-B — Core Determinism, Collections, Results, Hashing, Diagnostics

**Branch:** `feat/w1-b-core-determinism` · **Worktree:** `.slim/worktrees/w1-b-core-determinism`

## Scope

Only these paths may change:

- `src/CryBits.Core/Determinism/**`
- `src/CryBits.Core/Collections/**`
- `src/CryBits.Core/Results/**`
- `src/CryBits.Core/Hashing/**`
- `src/CryBits.Core/Diagnostics/**`
- `tests/CryBits.Core.Tests/Determinism/**`
- `tests/CryBits.Core.Tests/Collections/**`
- `tests/CryBits.Core.Tests/Results/**`
- `tests/CryBits.Core.Tests/Hashing/**`
- `tests/CryBits.Core.Tests/Diagnostics/**`

W1-A must be merged first. Do not edit the solution, props, packages, docs, or
other projects.

## Determinism

### `SplitMix64`

`readonly struct` with `SplitMix64(ulong seed)`, `NextUInt64()`, `NextUInt32()`.
Use the reference SplitMix64 constants and mixing. Callers use it only to seed
larger generators.

### `DeterministicRandom`

mutable `struct` with private state implementing xoshiro256** (see ADR-019; in-place advance is required):

- `Create(ulong seed)` — fill four state words with SplitMix64.
- `Fork(ulong streamId)` — derive an independent generator deterministically
  from the current state and the stream id without consuming the parent.
- `NextUInt64()`, `NextUInt32()`
- `NextInt32(int maxExclusive)` — unbiased rejection sampling; throws for
  `maxExclusive <= 0`.
- `NextInt64(long minInclusive, long maxExclusive)` — unbiased, overflow-safe.
- `NextBool(int numerator, int denominator)` — validate `0 <= numerator <= denominator`.
- `Capture()` / `Restore(DeterministicRandomState)` for replay.
- Passing the generator by `ref` or keeping it in a mutable local is the
  supported usage; copies diverge independently.
- `DeterministicRandomState` is a `readonly record struct` with four `ulong`
  words and no hidden mutable state.
- No `System.Random`, no `Guid.NewGuid`, no hashing of objects.

### `RandomStream`

Static stream ids: `Loot = 1`, `Ai = 2`, `Spawn = 3`, `Combat = 4`,
`Weather = 5`, `Party = 6`, `Trade = 7`, `Chat = 8`, `Content = 9`.

### `DeterministicSeed`

Static methods deriving a `ulong` seed from stable numeric inputs:

- `Derive(ulong worldSeed, ZoneId zone, Tick tick, uint stream)`
- `Derive(ulong worldSeed, uint stream)`

Use the raw `Guid` bytes of `ZoneId` (little-endian layout fixed by the
implementation), `tick.Value`, and `stream`. Never use `GetHashCode()`.

## Hashing

### `XxHash64`

Reference xxHash64 implementation:

- `Hash(ReadOnlySpan<byte> data, ulong seed = 0)`
- `Hash(ulong value)` hashing the 8 little-endian bytes.

Tests must include known vectors:

- empty input, seed 0 → `0xEF46DB3751D8E999`
- `"abc"` UTF-8, seed 0 → `0x44BC2CF5AD770999`

### `StateHasher`

Incremental canonical state hasher:

- `Append(ReadOnlySpan<byte>)`
- `Append(byte)`, `Append(ushort)`, `Append(int)`, `Append(uint)`,
  `Append(long)`, `Append(ulong)`, `Append(string)` (UTF-8)
- Integers are appended little-endian.
- `Value`, `Reset()`.
- Same sequence of appends always produces the same value; different order or
  different values produce a different value.

### `ContentHash`

SHA-256 content identity, 32 bytes stored as four `ulong` words (default struct
is valid and equals `Empty`):

- `Empty`
- `From(ReadOnlySpan<byte>)`, `FromUtf8(string)`
- `Parse(string hex)`, `ToHex()`
- `WriteTo(Span<byte>)`
- `Combine(ContentHash left, ContentHash right)` — SHA-256 of the concatenated
  32-byte values.
- equality and a stable `GetHashCode`.

Test the empty SHA-256 vector and hex round-trips.

## Collections

### `SparseSet<T>`

Dense storage with an id→dense index map:

- `Count`, `Contains(int id)`, `TryGet(int id, out T value)`
- `Add(int id, T value)` (throws on duplicate or negative id)
- `Set(int id, T value)` (add or update)
- `bool Remove(int id)`
- `GetAt(int denseIndex)`, `IdAt(int denseIndex)`
- `ReadOnlySpan<T> DenseValues`, `ReadOnlySpan<int> DenseIds`
- `Clear()`
- Arrays grow by doubling; removal uses swap-back; sparse indices are repaired.

### `BitSet256`

Four `ulong` words:

- `Set(int)`, `Clear(int)`, `Has(int)` with range checks
- `ClearAll()`, `Count` (popcount), `IsEmpty`
- `UnionWith`, `IntersectWith`, `ExceptWith`
- `Enumerate()` returning a `struct` enumerator over set indices in ascending order.

### `FixedString32` / `FixedString64` / `FixedString256`

`readonly struct` UTF-8 bounded strings backed by `[InlineArray(N)]` (32, 64, and 256 bytes):

- `static From(string value)`
- `Length`, `IsEmpty`, `AsSpan()`, `ToString()`
- equality, `GetHashCode`
- truncation must not split a UTF-8 multi-byte sequence.

## Results and diagnostics

### `Error` / `Result` / `Result<T>`

- `Error(string Code, string Message)`
- `Result`: `IsSuccess`, `Error`, `Ok()`, `Fail(Error)`
- `Result<T>`: `IsSuccess`, `IsFailure`, `Value`, `Error`, `Ok(T)`, `Fail(Error)`
- `default(Result)` and `default(Result<T>)` are failures (fail-closed).
- Accessing `Value` on failure or `Error` on success throws `InvalidOperationException`.
- No exceptions for expected control flow.

### `DiagnosticSeverity`, `Diagnostic`, `DiagnosticBag`

- `DiagnosticSeverity`: `Info`, `Warning`, `Error`
- `Diagnostic(string Code, DiagnosticSeverity Severity, string Message, string? Source = null)`
- `DiagnosticBag`: `Add`, `AddRange`, `Items`, `Count`, `ErrorCount`,
  `WarningCount`, `HasErrors`, `Clear`.

## Tests

Cover:

- RNG reproducibility for the same seed; divergence for different seeds and
  forked streams; state capture/restore; range bounds; argument validation.
- Known xxHash64 vectors; state hasher order sensitivity; SHA-256 empty vector.
- SparseSet add/remove/reuse/grow/clear stress; dense spans valid.
- BitSet set/clear/union/intersection/except/enumeration order.
- FixedString ASCII, multibyte truncation, equality, empty.
- Result success/failure semantics.
- DiagnosticBag counts and error detection.

## Acceptance

```bash
dotnet build src/CryBits.Core/CryBits.Core.csproj -c Debug --nologo
dotnet test tests/CryBits.Core.Tests/CryBits.Core.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

At most four commits:

1. `feat(core): add deterministic random streams`
2. `feat(core): add hashing and state fingerprints`
3. `feat(core): add deterministic collections`
4. `feat(core): add result and diagnostic primitives`

Each body references `Refs: W1-B`.
