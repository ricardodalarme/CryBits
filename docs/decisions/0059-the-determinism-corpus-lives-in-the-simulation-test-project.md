# ADR-059: The determinism corpus lives in the simulation test project

**Status:** accepted · 2026-10-24

The W10 spec and the architecture test table name a standalone
`CryBits.Tests.Determinism` project. A one-corpus project is YAGNI: the W4-L
harness already owns the scenario, the canonical record, and the fixtures, and
splitting them would create a second build/test surface for the same evidence.

The gate is `tests/CryBits.Simulation.Tests --filter "FullyQualifiedName~Harness"`
(56 facts), run on all three OSes by the `determinism` CI job with
`CRYBITS_REQUIRE_DETERMINISM=1`. The corpus is a checked-in file with a pinned
fingerprint; regeneration is an explicit local step and CI never regenerates.

Coverage limits recorded here: party XP sharing and zone handoff are not
exercised (no `ExperienceAwardedEvent` producer from kills, no pending
`ZoneTransfer` writer). W10-C owns both. W10-E must not treat this gate as
covering them.
