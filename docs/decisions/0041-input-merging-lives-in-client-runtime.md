# ADR-041: Input merging lives in `Client.Runtime`

**Status:** accepted · 2026-10-23

`CryBits.Input` owns backend sampling and action maps and exposes neutral action
state (`InputSample`/`IInputSource`). `CryBits.Client.Runtime.Input` owns the
focus-aware router that merges sources into `InputFrame` (it may reference
`CryBits.Input`). `CryBits.Input` must not reference client runtime types; that
would invert the layer. The W8-F spec is amended accordingly.
