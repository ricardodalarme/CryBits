# ADR-079: Tile size is a game setting

**Status:** accepted · 2026-12-22

`game.json` sets the tile size in pixels: 16, 32, 48 or any even number from 8 to 128. One
size per game, 32 by default.

- Only drawing, the editor and image import use pixels. The simulation uses units per tile,
  so speed and range in tiles do not change with tile size.
- Pixels are calculated from the full position and then rounded. The current code divides
  1,024 by the tile size first, which is wrong for 48.
- Characters and objects can be any size. They do not have to fit a tile.

**Why.** Tilesets come in different sizes. A fixed 32 pixels excludes most of them.

**Cost.** Changing the size later needs new art, so the editor warns about it.
