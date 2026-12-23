# ADR-035: Keyframe wire ids must be declared before framing

**Status:** accepted · 2026-10-23

`FrameCodec` rejects undeclared message ids. Snapshot keyframes reserve ids 9/10;
they are declared in `MessageIds` (`KeyframeRequest`, `KeyframeResponse`) and
routed by `SnapshotChannels`, so a keyframe is framed only when its id is
declared.
