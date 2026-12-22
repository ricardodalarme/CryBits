# ADR-024: Frozen hash and RNG vectors are replay contracts

**Status:** accepted · 2026-10-23

The SplitMix64, xoshiro256**, xxHash64, StateHasher, DeterministicSeed, and
SHA-256 goldens are permanent replay contracts. A behavior change requires an
explicit versioning decision and a new contract; never regenerate expected
values to make a failing test pass.
