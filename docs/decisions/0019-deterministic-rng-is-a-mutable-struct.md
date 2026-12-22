# ADR-019: Deterministic RNG is a mutable struct

**Status:** accepted · 2026-10-23

`SplitMix64` and `DeterministicRandom` are mutable `struct`s with private state.
The spec's `readonly struct` wording was a placeholder; in-place advance is
required by the `Next*` contract and `Capture`/`Restore` replay. Value
semantics are intentional: a copy diverges independently. Callers must pass the
generator by `ref` or keep it in a mutable local; never store it in a `readonly`
field or a by-value property when advance is expected.

`Fork` folds the 256-bit parent state into a 64-bit fingerprint; it is a
deterministic stream splitter for gameplay, not a cryptographic separator.
