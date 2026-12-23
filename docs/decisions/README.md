# Decisions

One file per decision. Numbers match the `ADR-0xx` references in code comments.

- **accepted**: agreed, follow it. The code may not have caught up; check the matching ticket.
- **proposed**: recommended, waiting for the maintainer. Do not build on it yet.
- **superseded**: kept for history.

New decision: copy the shape of a recent file, take the next number, start as `proposed`.

## Current direction

| ADR | Decision | Status |
|---|---|---|
| 062 | [MonoGame draws the game, Skia draws the editor](0062-monogame-draws-the-game-skia-draws-the-editor.md) | accepted |
| 063 | [UDP through LiteNetLib is the default transport](0063-udp-through-litenetlib-is-the-default-transport.md) | accepted |
| 064 | [Content is a local folder](0064-content-is-a-local-folder-first.md) | accepted |
| 065 | [Games and features are modules composed in C#](0065-games-and-features-are-modules-composed-in-c.md) | accepted |
| 066 | [Contracts are declared once, in C#](0066-contracts-are-declared-once-in-c.md) | accepted |
| 067 | [One vocabulary for conditions, effects and commands](0067-one-vocabulary-for-conditions-effects-and-commands.md) | accepted |
| 068 | [From 37 projects to 16](0068-from-37-projects-to-about-17.md) | accepted |
| 069 | [A faulted zone restarts](0069-a-faulted-zone-restarts.md) | accepted |
| 070 | [Stats, equipment slots and item categories are data](0070-stats-equipment-slots-and-item-categories-are-data.md) | accepted |
| 071 | [Names are identity, numbers are derived](0071-names-are-identity-numbers-are-derived.md) | accepted |
| 072 | [Modules own their save data](0072-modules-own-their-save-data.md) | accepted |
| 073 | [One map instance is one zone](0073-one-map-instance-is-one-zone.md) | accepted |
| 074 | [Three levels: events, C# scripts and modules](0074-three-levels-events-c-scripts-and-modules.md) | accepted |
| 075 | [Snapshots fit one packet and are prioritised](0075-snapshots-fit-one-packet-and-are-prioritised.md) | accepted |
| 076 | [Zero-setup development, SQLite first](0076-zero-setup-development-sqlite-first.md) | accepted |
| 077 | [Gum draws the game's interface](0077-gum-draws-the-game-interface.md) | accepted |
| 078 | [Characters move freely](0078-characters-move-freely.md) | accepted |
| 079 | [Tile size is a game setting](0079-tile-size-is-a-game-setting.md) | accepted |
| 080 | [Characters are layers with named animations](0080-characters-are-layers-with-named-animations.md) | accepted |
| 081 | [Visual effects are content](0081-visual-effects-are-content.md) | accepted |
| 082 | [Accounts and characters are created on the server](0082-accounts-and-characters-are-created-on-the-server.md) | accepted |
| 083 | [Live games can be updated](0083-live-games-can-be-updated.md) | accepted |
| 084 | [AI agents use CryBits through one MCP server](0084-ai-agents-use-crybits-through-one-mcp-server.md) | accepted |
| 085 | [The editor uses Nox, movable panels and a property grid](0085-the-editor-uses-nox.md) | accepted |
| 086 | [Login uses TLS 1.3 and game traffic uses connect-token keys](0086-secure-login-and-connect-tokens.md) | accepted |

## Earlier decisions

All accepted unless the file says superseded.

| ADR | Decision |
|---|---|
| 000 | [Accepted target decisions](0000-accepted-target-decisions.md) |
| 001 | [Additive rewrite behind an isolated legacy tree](0001-additive-rewrite-behind-an-isolated-legacy-tree.md) |
| 002 | [Stay on .NET 11 RC2 until GA is installed](0002-stay-on-net-11-rc2-until-ga-is-installed.md) |
| 003 | [One solution, isolated outputs](0003-one-solution-isolated-outputs.md) |
| 004 | [Worktree lanes and fast-forward integration](0004-worktree-lanes-and-fast-forward-integration.md) |
| 005 | [xUnit v3 on Microsoft.Testing.Platform](0005-xunit-v3-on-microsoft-testing-platform.md) |
| 006 | [Custom sparse-set ECS first, archetypes only if measured](0006-custom-sparse-set-ecs-first-archetypes-only-if-measured.md) |
| 007 | [Schema-first generation with a committed generator](0007-schema-first-generation-with-a-committed-generator.md) |
| 008 | [QUIC as the production transport, loopback as the default test transport](0008-quic-as-the-production-transport-loopback-as-the-default-tes.md) (superseded) |
| 009 | [EF Core with provider parity](0009-ef-core-with-provider-parity.md) |
| 010 | [Content bundles are the runtime source of truth](0010-content-bundles-are-the-runtime-source-of-truth.md) |
| 011 | [No product `InternalsVisibleTo`](0011-no-product-internalsvisibleto.md) |
| 012 | [The legacy engine is deleted before parity](0012-legacy-cutover-is-explicit-and-gated.md) |
| 013 | [Entity keys are created at authority boundaries, never inside a tick](0013-entity-keys-are-created-at-authority-boundaries-never-inside.md) |
| 014 | [Content revisions are equality tokens, not ordering tokens](0014-content-revisions-are-equality-tokens-not-ordering-tokens.md) |
| 015 | [`TickContext` carries `ContentRevision`, not `ContentSnapshot`](0015-tickcontext-carries-contentrevision-not-contentsnapshot.md) |
| 016 | [Scheduler cadence is `TickCadence`, not `TickRate`](0016-scheduler-cadence-is-tickcadence-not-tickrate.md) |
| 017 | [`TickDuration` is scheduler-facing and truncated](0017-tickduration-is-scheduler-facing-and-truncated.md) |
| 018 | [Integer rounding conventions are explicit](0018-integer-rounding-conventions-are-explicit.md) |
| 019 | [Deterministic RNG is a mutable struct](0019-deterministic-rng-is-a-mutable-struct.md) |
| 020 | [`Result` is fail-closed](0020-result-is-fail-closed.md) |
| 021 | [`StateHasher.Append(string)` is raw; frame fields explicitly](0021-statehasher-append-string-is-raw-frame-fields-explicitly.md) |
| 022 | [Fixed strings are inline, rune-safe, and copyable](0022-fixed-strings-are-inline-rune-safe-and-copyable.md) |
| 023 | [SparseSet dense order is not canonical](0023-sparseset-dense-order-is-not-canonical.md) |
| 024 | [Frozen hash and RNG vectors are replay contracts](0024-frozen-hash-and-rng-vectors-are-replay-contracts.md) |
| 025 | [Map tile indices are map-scoped palette indices](0025-map-tile-indices-are-map-scoped-palette-indices.md) |
| 026 | [NPC placement respawn overrides the definition](0026-npc-placement-respawn-overrides-the-definition.md) |
| 027 | [Animated tiles resolve frames from the asset descriptor](0027-animated-tiles-resolve-frames-from-the-asset-descriptor.md) |
| 028 | [`CryBits.Simulation.Movement` namespace shadows the `Movement` component](0028-crybits-simulation-movement-namespace-shadows-the-movement-c.md) |
| 029 | [Movement arrival is revalidated by the system, not the kernel](0029-movement-arrival-is-revalidated-by-the-system-not-the-kernel.md) |
| 030 | [Paths are capped at `PathFollow.Capacity` (64)](0030-paths-are-capped-at-pathfollow-capacity-64.md) |
| 031 | [A missing published chunk is blocked](0031-a-missing-published-chunk-is-blocked.md) |
| 032 | [Aborted ticks are never valid baselines](0032-aborted-ticks-are-never-valid-baselines.md) |
| 033 | [One system graph per zone; instances stateless or per-zone](0033-one-system-graph-per-zone-instances-stateless-or-per-zone.md) |
| 034 | [Snapshot wire DTOs are protocol-local mirrors](0034-snapshot-wire-dtos-are-protocol-local-mirrors.md) |
| 035 | [Keyframe wire ids must be declared before framing](0035-keyframe-wire-ids-must-be-declared-before-framing.md) |
| 036 | [Peer rejection is terminal and its detail is untrusted](0036-peer-rejection-is-terminal-and-its-detail-is-untrusted.md) |
| 037 | [Graphics/codec versions are format-relevant](0037-graphics-codec-versions-are-format-relevant.md) |
| 038 | [PostgreSQL-backed tests are mandatory before persistence integration](0038-postgresql-backed-tests-are-mandatory-before-persistence-int.md) |
| 039 | [Production snapshots ride a reliable ordered stream with coalescing](0039-production-snapshots-ride-a-reliable-ordered-stream-with-coa.md) (superseded) |
| 039a | [One coalesced payload is one complete snapshot](0039a-one-coalesced-payload-is-one-complete-snapshot.md) (superseded) |
| 040 | [Movement commands are one-tile intents integrated per tick](0040-movement-commands-are-one-tile-intents-integrated-per-tick.md) |
| 041 | [Input merging lives in `Client.Runtime`](0041-input-merging-lives-in-client-runtime.md) |
| 042 | [Content revision switching is a host flow](0042-content-revision-switching-is-a-host-flow.md) |
| 040a | [Intra-tick movement order is advance-then-start](0040a-intra-tick-movement-order-is-advance-then-start.md) |
| 043 | [MonoGame 3.8.6 is the target rendering/audio runtime](0043-monogame-3-8-6-is-the-target-rendering-audio-runtime.md) |
| 044 | [Client event-stream contract is the UI boundary](0044-client-event-stream-contract-is-the-ui-boundary.md) |
| 045 | [Equipment modifiers feed every derived stat through one path](0045-equipment-modifiers-feed-every-derived-stat-through-one-path.md) |
| 046 | [Shop currency is a single catalog rule until the content field lands](0046-shop-currency-is-a-single-catalog-rule-until-the-content-fie.md) |
| 047 | [Timed potion effects are unsupported until the effect domain lands](0047-timed-potion-effects-are-unsupported-until-the-effect-domain.md) |
| 048 | [Ground items are component id 17](0048-ground-items-are-component-id-17.md) |
| 049 | [Runtime tie-breaks use handle index, never EntityKey order](0049-runtime-tie-breaks-use-handle-index-never-entitykey-order.md) |
| 050 | [Spawn-policy masks follow the simulation archetype](0050-spawn-policy-masks-follow-the-simulation-archetype.md) |
| 051 | [Session actors own lifecycle; ingress consumes a command sink](0051-session-actors-own-lifecycle-ingress-consumes-a-command-sink.md) |
| 052 | [W7-G content access goes through the content client](0052-w7-g-content-access-goes-through-the-content-client.md) (superseded) |
| 053 | [Trade registries are zone-scoped; parties are world-scoped](0053-trade-registries-are-zone-scoped-parties-are-world-scoped.md) |
| 054 | [Gameplay commands and events need a generated wire schema](0054-gameplay-commands-and-events-need-a-generated-wire-schema.md) |
| 055 | [Tick faults degrade health; they do not falsify "running"](0055-tick-faults-degrade-health-they-do-not-falsify-running.md) |
| 056 | [Gameplay decode binding is a server adapter (W7-F/W7-H)](0056-gameplay-decode-binding-is-a-server-adapter-w7-f-w7-h.md) |
| 057 | [Wire aliases are never reused; interest owns them on the tick](0057-wire-aliases-are-never-reused-interest-owns-them-on-the-tick.md) |
| 058 | [The server content client transitively carries the compiler](0058-the-server-content-client-transitively-carries-the-compiler.md) |
| 059 | [The determinism corpus lives in the simulation test project](0059-the-determinism-corpus-lives-in-the-simulation-test-project.md) |
| 060 | [.NET 11 GA and the refreshed package graph](0060-net-11-ga-and-the-refreshed-package-graph.md) |
| 061 | [Package survey decisions](0061-package-survey-decisions.md) |
