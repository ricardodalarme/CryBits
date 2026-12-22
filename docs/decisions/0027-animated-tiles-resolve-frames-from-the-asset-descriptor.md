# ADR-027: Animated tiles resolve frames from the asset descriptor

**Status:** accepted · 2026-10-23

`TileFlags.Animated` means the renderer uses the referenced asset's
`AssetDescriptor.Frames`. Schema v1 has no separate per-tile animation sequence.
W2-D requires animated assets to declare at least one frame with a positive
duration.
