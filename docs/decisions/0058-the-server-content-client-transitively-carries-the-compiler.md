# ADR-058: The server content client transitively carries the compiler

**Status:** accepted · 2026-10-24

> The content service is deleted ([ADR-064](0064-content-is-a-local-folder-first.md)); read its mentions as history.

ADR-052 routes live content access through `CryBits.Content.Client`. That client
references `Content.Workspace` (draft editing) which references
`Content.Compiler`, so `CryBits.Server.Composition` transitively ships
SkiaSharp/HarfBuzzSharp native assets even though the server never compiles
content. The edges are explicit in the csproj and the architecture row, and the
artifact is server-only, so this is accepted for now.

Consequences:
- ADR-037's version pin applies to the content service and the server image
  alike; a Skia/HarfBuzz bump is a server redeploy event.
- A narrow live-content client (contracts + download/watch only) is the
  preferred follow-up if artifact size or native-asset surface becomes a
  problem. Do not split it silently: it is a new package and an ADR.
- `Content.Format` remains the runtime decoder home; it must never reference the
  compiler. The duplicated chunk/asset readers are the accepted stopgap until
  the codecs move down.
- `Content.Format` owns runtime decoding; the content service and editors own
  compilation. A runtime reader must stay bounds-checked and non-throwing.
