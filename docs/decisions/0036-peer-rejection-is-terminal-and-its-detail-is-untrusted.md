# ADR-036: Peer rejection is terminal and its detail is untrusted

**Status:** accepted · 2026-10-23

A peer `ProtocolError` terminates the session exactly once, without a reply.
`AcceptProtocolError` is terminal in every state, including Closed. Never log
the peer-supplied `Detail` verbatim: log the numeric code and a bounded,
sanitized snippet. Branch on `HandshakeStep.Action`, not on `Error != null`;
`HandshakeStep.IsTerminal` covers both rejection and termination.
