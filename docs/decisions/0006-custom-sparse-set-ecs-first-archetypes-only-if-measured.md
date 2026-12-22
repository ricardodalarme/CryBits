# ADR-006: Custom sparse-set ECS first, archetypes only if measured

**Status:** accepted · 2026-10-23

The simulation uses sparse-set component columns with generational handles,
bitset signatures, immutable struct components, and ascending-index query
order. Archetype storage is not introduced until a benchmark proves a need.

**Why:** sparse sets keep component evolution simple, avoid structural-move
complexity, and give deterministic iteration. The expected entity counts for a
2D ORPG do not justify archetype churn.
