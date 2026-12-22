# ADR-043: MonoGame 3.8.6 is the target rendering/audio runtime

**Status:** accepted · 2026-10-23

> Confirmed by ADR-062.

The target game runtime uses `MonoGame.Framework.DesktopGL` 3.8.6 and
`MonoGame.Content.Builder.Task` 3.8.6. The legacy tree has no MonoGame
dependency (the pre-rewrite editors still use SFML), so central transitive
pinning cannot disturb it. SkiaSharp 3.119.4 / HarfBuzzSharp 8.3.1.3 stay for
the editors and content compiler (ADR-037).

W8-D (rendering) and W8-F (audio/input) own the package additions. Do not add
MonoGame to the solution while another lane owns `Directory.Packages.props` or
`CryBits.slnx`; sequence the shared-file change after that lane merges.
