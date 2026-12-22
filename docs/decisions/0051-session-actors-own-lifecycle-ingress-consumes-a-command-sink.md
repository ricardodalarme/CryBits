# ADR-051: Session actors own lifecycle; ingress consumes a command sink

**Status:** accepted · 2026-10-24

A transport callback may only enqueue an immutable session message. It must never
await drain, persistence, party, or world work. The session actor owns lifecycle
and exposes an `ISessionCommandSink` (bounded, session-scoped) carrying
`(session, channel, sequence, payload)` for the ingress layer.

- W7-A/B own accept/drain/timeout/framed rejection and the sink seam.
- W7-D's `Ingress/**` consumes the sink; it does not reach into `Sessions/**`
  or `Server.Composition/**`. If W7-D needs a lifecycle change, it is a W7-B
  amendment, not a drive-by edit.
- Drain and message processing share one owner/gate; no message is processed
  once `Draining` starts, and drain steps/close/disconnect each run exactly
  once.
- Protocol errors and auth refusals are sent as W5-C frames, never raw payload
  bytes.
- The `Active` idle deadline refreshes on valid activity.
