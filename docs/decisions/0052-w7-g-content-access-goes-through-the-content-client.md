# ADR-052: W7-G content access goes through the content client

**Status:** accepted · 2026-10-24

> Superseded by ADR-064: the service is now optional. Still describes the code until the matching ticket lands.

`Server` may reference `Content`/`Content.Store`, but the live content agent
(W7-G) needs `Content.Client`/`Content.Service.Contracts`. Add those edges to
`Server.Composition` (or host the adapter in a composition-layer project) and
record the edge before W7-G starts. `Server` must never reference
`Content.Service`.
