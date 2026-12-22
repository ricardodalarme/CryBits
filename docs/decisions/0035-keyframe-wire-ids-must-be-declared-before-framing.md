# ADR-035: Keyframe wire ids must be declared before framing

**Status:** accepted · 2026-10-23

`FrameCodec` rejects undeclared message ids. Snapshot keyframes reserve ids 9/10
only protocol-locally; until `protocol/*.cbs` declares them, a keyframe cannot
be framed. W7-F must add the declarations (append-only) before relying on the
keyframe path.
