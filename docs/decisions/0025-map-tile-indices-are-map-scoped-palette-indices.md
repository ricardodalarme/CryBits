# ADR-025: Map tile indices are map-scoped palette indices

**Status:** accepted · 2026-10-23

`MapDefinition.AssetPalette` is an immutable `ImmutableArray<AssetId>` shared by
all chunks and layers. `TileLayer.AssetIndex` is a `ushort` index into that
palette. This avoids duplicating asset IDs in every tile and gives the bundle
compiler one canonical palette per map. W2-D validates every index and the
palette length (max 65535).
