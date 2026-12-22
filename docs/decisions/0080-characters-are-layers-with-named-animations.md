# ADR-080: Characters are layers with named animations

**Status:** accepted · 2026-12-22

- A **sprite sheet** defines named animations such as `idle`, `walk`, `attack`, `cast`,
  `hurt` and `death`, in 1, 4 or 8 directions. Games and modules can add names.
- A **look** is an ordered list of layers: body, hair, clothes, weapon. Each layer has a
  sheet and an optional colour.
- Equipment can add a layer, so other players see what someone wears.
- The server sends what a character is doing and wearing. The client chooses frames.
- A missing animation uses `idle`. A missing direction uses the nearest one.
- Combat timing lives in the attack or spell, never in the animation. Art cannot change
  the rules.

**Why.** One image per class makes everyone look the same, and nothing plays the frames
that content already stores.

**Cost.** Layers must share the same frame layout, so the editor checks it. Several layers
per character mean more sprites to draw.
