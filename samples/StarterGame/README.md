# Starter game

A village with a trader and, past the east road, wilds full of spiders.

```bash
dotnet run --project src/CryBits.Content.Cli -- build samples/StarterGame --output artifacts/game
```

This writes `artifacts/game/content.cbz`.

## Character sheets

Each sheet is 3 columns by 4 rows of 32x32 frames. Rows face up, right, down and left, in the
order of the `Direction` values. Column 0 stands; columns 1 and 2 are steps. So the frame of a
direction and step is `(direction - 1) * 3 + column`.

## Tilesets

The first cell of the first tileset of a map is its empty cell, so keep it transparent. The
editor's eraser writes it.
