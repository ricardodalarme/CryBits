# ADR-022: Fixed strings are inline, rune-safe, and copyable

**Status:** accepted · 2026-10-23

`FixedString32/64/256` are inline UTF-8 value types with stable sizes (33/65/258
bytes). Truncation never splits a multi-byte sequence. `AsSpan()` is valid only
for the lifetime of the value; use `CopyTo`/`TryCopyTo` when the bytes must
outlive a by-value property access. They are safe in unmanaged components.
