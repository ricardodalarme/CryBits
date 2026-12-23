# Tiled example fixture

`tiled-example.json` is a small original Tiled map created for this repository's importer tests.
It is released under CC0 1.0 (public domain) and contains no third-party art: the tileset refers to
an image path only, and the tests supply the asset identity through `TiledImportContext.ResolveImage`.

It covers:

- an embedded tileset with tile collision from a tile property and from a tile object group;
- a named ground and fringe tile layer, with flipped tiles in the fringe layer;
- an object layer with a player spawn, a warp, an unsupported prop object, and a tile object;
- a third tile layer and an image layer that the importer reports as skipped.
