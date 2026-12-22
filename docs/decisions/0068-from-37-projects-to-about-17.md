# ADR-068: From 37 projects to 16

**Status:** accepted · 2026-12-22, amended the same day by the owner's layout decisions

**Replaces:** the 37-project layout in the archived specification

Projects exist where something ships or deploys separately, or where a boundary
needs the compiler to enforce it. Otherwise use folders. The layout is in
[the overview](../architecture/README.md#projects).

- All projects sit flat in `src/`, with tests in `tests/`.
- There are 16 of them.
- `Server.App` and `Client.App` are thin executables. `Server` and `Client` are libraries.
- `Rendering` has no backend. The Skia backend lives inside `Editor`, the MonoGame
  backend inside `Client`.
- Single-player is the client starting a local server program. The client never contains
  server code.
- The move happens now, before more features, by one agent: move folders first, rename
  namespaces in later commits.

**Why.** 37 projects for one product slows builds, multiplies lock files and makes
the code harder to learn.

**Done** on 2026-12-22 except `Networking`, which waits for the messages to leave `.cbs`.
`Cli` also references `Client`, because `crybits mcp` plays the game.

**Consequences.** Boundaries that disappear as project edges are kept as
architecture tests. Build settings, the affected-test script and the gates read the
solution instead of naming projects, so moves need no tooling change.
