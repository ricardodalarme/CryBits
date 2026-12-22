# ADR-030: Paths are capped at `PathFollow.Capacity` (64)

**Status:** accepted · 2026-10-23

`Pathfinder` bounds discovered nodes, not path length. The kernel component
packs at most 64 steps. A consumer must cap the search (`maxSteps`) or truncate
and repath before `WithPath`; never pass a longer path. W4-I's NPC path system
owns the repath policy.
