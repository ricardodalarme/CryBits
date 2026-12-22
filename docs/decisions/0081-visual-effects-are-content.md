# ADR-081: Visual effects are content

**Status:** accepted · 2026-12-22

A visual effect is a definition with a timeline of parts: animated sprites, particles,
light, screen shake, colour flash and sound. Hits, spells, items, status effects, map events
and scripts start one by name.

- The server says which effect starts, where and on whom. The client draws it. Effects never
  change the game's state.
- Effects follow a character, fly with a projectile or stay in place.
- The client limits particles and drops the least important first.
- Players can reduce flashing and shaking.
- Game and editor preview use the same effect code. MonoGame and Skia draw the result.

**Why.** Game makers should create a fireball without code, and use it everywhere.

**Cost.** The draw list needs additive blending and lights, in both renderers.
