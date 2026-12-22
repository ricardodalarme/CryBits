# ADR-061: Package survey decisions

**Status:** accepted · 2026-12-22

- **SkiaSharp/HarfBuzz:** pinned to the Avalonia 12.2.2-tested pair
  (3.119.4 / 8.3.1.3) rather than latest (4.159.0 / 15.0.0.100). The editor
  process hosts Avalonia.Skia and the content compiler together, so versions
  cannot be isolated; binary compatibility with a precompiled Avalonia.Skia is
  not guaranteed across the SkiaSharp 4 major. Revisit when Avalonia.Skia
  declares SkiaSharp 4 (then bump both together and regenerate atlases/goldens).
- **Roslyn (`Microsoft.CodeAnalysis.*`):** stay at 5.12.0. The SDK 11.0.101
  compiler is 5.12.0.0; analyzers built against 5.13.0 fail with CS9057. Bump
  only alongside an SDK whose compiler matches.
- **Argon2 (`Konscious.Security.Cryptography.Argon2` 1.3.1):** kept. It is
  pure-managed (no libsodium native dependency), covered by auth tests, and
  slow upstream cadence is acceptable for a stable algorithm. Revisit only if a
  security fix or platform constraint appears.
- **Legacy-only packages** (`CommandLineParser`, LiteNetLib, linq2db,
  MemoryPack, Iguina/SFML, BCrypt, ZLogger) are frozen with the legacy tree per
  AGENTS.md; do not churn them. If the legacy CLI is ever touched,
  `System.CommandLine` 3.0.1 is the replacement candidate.
- **Property grids** (replaced by [ADR-085](0085-the-editor-uses-nox.md)): the target editors use hand-authored typed forms and
  compiled bindings; no reflection property-grid package is referenced. If one
  is ever needed, choose a single provider (`bodong.Avalonia.PropertyGrid` is
  the active established option; Nox is first-party) rather than referencing
  both as the legacy editor does.
- **Spectre.Console.Cli 0.57.2** stays for the content CLI; a move to
  `System.CommandLine` 3.0.1 is optional and out of scope.
