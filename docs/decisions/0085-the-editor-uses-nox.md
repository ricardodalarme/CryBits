# ADR-085: The editor uses Nox, movable panels and a property grid

**Status:** accepted · 2026-12-22 · replaces the property grid part of [ADR-061](0061-package-survey-decisions.md)

- **Theme:** [Nox.Avalonia](https://github.com/ricardodalarme/Nox.Avalonia), made for game
  editors. Views use its colours and never write their own.
- **Panels:** Dock.Avalonia through `Nox.Avalonia.Dock`. People can move, float and close
  panels, and the layout is remembered.
- **Properties:** `Nox.Avalonia.PropertyGrid`, which themes `bodong.Avalonia.PropertyGrid`. The
  first use is map settings: name, music, light, weather and fog. Generated definition forms
  use it next.

**How the property grid fits immutable data.** Content records never change in place. The grid
gets an adapter that describes the record's properties. Reading returns the current value.
Writing creates a workspace edit, exactly like painting a tile. Undo, validation and saving
therefore work the same everywhere, and the grid's own undo is off.

**Why.** Hand-written forms take 300 to 380 lines per definition, and every module would need
one. A small test edited a record through such an adapter without changing it in place.

**Costs.** The grid finds properties by reflection, so the editor is not trimmed or compiled
ahead of time. The game never references it. Nox and the grid must follow Avalonia's major
version, so they are updated together.
