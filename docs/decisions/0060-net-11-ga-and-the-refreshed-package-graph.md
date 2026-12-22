# ADR-060: .NET 11 GA and the refreshed package graph

**Status:** accepted · 2026-12-22

- SDK pinned to 11.0.101 (`allowPrerelease: false`); runtime 11.0.1.
- Roslyn (`Microsoft.CodeAnalysis.*`) stays at **5.12.0** because the SDK
  11.0.101 compiler is 5.12.0.0 and analyzers built against 5.13.0 fail with
  CS9057. Bump only when the SDK ships a matching compiler.
- Avalonia group (Avalonia, Desktop, Fonts.Inter, Themes.Fluent, Skia, Headless)
  at 12.2.2; SkiaSharp **3.119.4** / HarfBuzzSharp **8.3.1.3** (the pair
  Avalonia.Skia 12.2.2 declares and is tested against). SkiaSharp 4.159.0 /
  HarfBuzzSharp 15.0.0.100 build and pass content tests, but the editor process
  cannot isolate versions (`Content.Workspace -> Content.Compiler -> SkiaSharp`)
  and Avalonia.Skia is precompiled against 3.x, so 4/15 are deferred until
  Avalonia supports SkiaSharp 4. The `SKSamplingOptions` `DrawImage` overload
  is already used and compiles against both.
- EF Core 11.0.1, Npgsql.EntityFrameworkCore.PostgreSQL 11.0.0, Testcontainers
  4.17.0; Microsoft.Extensions/Data.Sqlite 11.0.1.
- Grpc 2.85 / Grpc.Tools 2.86, Google.Protobuf 3.37.1, xunit.v3 4.0.4,
  Microsoft.NET.Test.Sdk 18.13.0, MonoGame 3.8.6.1, legacy-only packages
  (LiteNetLib 2.1.5, linq2db 6.6.0, MemoryPack 1.22.0, Iguina 1.1.11, Avalonia
  editor add-ons) updated in the same pass.
- Local machines need the 11.0.101 SDK visible to whichever `dotnet` muxer is on
  PATH (mise/dotnetup); `global.json` has `allowPrerelease: false`.
