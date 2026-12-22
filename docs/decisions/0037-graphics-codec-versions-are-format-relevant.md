# ADR-037: Graphics/codec versions are format-relevant

**Status:** accepted · 2026-10-23

Content compilation pins SkiaSharp 3.119.4 and HarfBuzzSharp 8.3.1.3, aligned
with the legacy editor graph because central transitive pinning couples them. A
Skia/HarfBuzz update is a format event: regenerate the golden bundle and
invalidate caches. A Zstd codec bump is likewise a bundle-format event.
