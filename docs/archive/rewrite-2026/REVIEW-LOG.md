# Review Log

Independent review is a gate, not a formality. This log records the reviewer,
verdict, and the remediation outcome for each package. The authoritative status
is [`STATUS.md`](STATUS.md).

| Package | Lane commits | Tests | Reviewer | Verdict | Outcome |
|---|---|---|---|---|---|
| W1-A | 4 (`030842c0`..`95eebf5b`) | 310 | `@oracle` | PASS WITH WARNINGS → PASS | Rect-edge overflow, invariant `ToString`, `TickContext` validation, and edge tests fixed; merged at `51b9aacc`. |
| W1-B | 5 (`b88ddac9`..`7bc23f66`) | 591 | `@oracle` | PASS WITH WARNINGS → PASS | XxHash tail safety, StateHasher framing, FixedString copy/layout, DiagnosticBag encapsulation, and replay-contract tests fixed; merged at `7bc23f66`. |
| W5-A | 4 (`17dcccb4`..`9c190610`) | 789 | `@oracle` | FAIL → PASS | Reserved ranges now coalesce canonically; frontend gate, default/type validation, recovery, diagnostics ordering, and flag rules added. Merged at `9c190610`. |
| W2-A | 5 (`3c04973b`..`34397891`) | 879 | `@oracle` | PASS WITH WARNINGS → PASS | Localization semantics/determinism, 30 Hz rule defaults, progression overflow, asset validation, ImmutableArray normalization, parity fields, and the ParamName fix are merged at `34397891`. |
| W2-B | 4 (`662471db`..`7c0b22f8`) | 1049 | `@oracle` | PASS WITH WARNINGS → PASS | Manifest/payload validation, tile-geometry inverses, canonical attribute order, palette/placement invariants, and map tests are merged at `7c0b22f8`. |
| W3-A | 3 (`887b9a2e`..`4235597a`) | 976 | `@oracle` | PASS WITH WARNINGS → PASS | ItemStack amount invariants, stable field hashing, slot-span copy helpers, target sentinels, catalog policy, and golden-size tests are merged at `4235597a`. |
| W5-E | 3 + remediation | 940 | `@oracle` | FAIL | Receive-window overshoot, reliable-ordered wedge, unbounded reassembly, metric/draw-order/close-reason gaps. Remediation in flight. |
| W5-B | 8 | 1306 | `@oracle` | FAIL → PASS | Duplicate wire-id rules, C#/BCL name reservation, structs, hash32, merged schema hash, channel table, non-throwing decode, and encoder-name fix merged at `0cb98d60`. |
| W6-A | 3 + remediation | 974 | `@oracle` | FAIL | Party leader invariant, account/party concurrency, password redaction, outbox retry state, content activation, version ownership. Remediation in flight. |
| W2-C | 2 | 1056 | `@oracle` | PASS WITH WARNINGS → PASS | Empty-revision guard, singleton catalog sharing, and WithRevision idempotence merged at `b0859eba`. |
| W6-A | 5 | 1018 | `@oracle` | FAIL → PASS | Party leader revalidation, version ownership, password redaction, outbox retry state, single-Live activation, JSON round-trip, and structural equality merged after the focused re-review. |
| W2-D | 3 | 1231 | `@oracle` | FAIL → PASS | Palette-index, animated-frame, manifest, class-start, overflow-bounds, and mirror validation merged at `b3db3fab`. |
| W2-E | 4 | 1228 | `@oracle` | PASS WITH WARNINGS → PASS | Canonical CBND magic, RFC 9562 revision bytes, aggregate bound, non-canonical compression, and writer/reader totality merged at `065ab7f4`. |
| W5-E | 4 | 970 | `@oracle` | FAIL → PASS | Receive-window reservation, reliable-no-drop, bounded reassembly, metrics, close reason, and draw-order fixes merged at `a1721843`. Residual latency/byte-budget warnings noted for W5-F. |
| W3-B | 4 | 1247 | `@oracle` | PASS WITH WARNINGS → PASS | Structured `CommandValidationException`/ingress mapping, `InvalidMessage`, fragment cap, blittability/no-attribute tests merged at `9acce69e`. Enum doc drift to reconcile. |
| W4-A | 4 | 1237 | `@oracle` | FAIL → PASS | Destroyed-slot `Forget`, write-scope structural guard, internalized mutators, tick advance, handle lookup, and `Create`/`CreateExternal` merged at `3c9ac485`. Residual write-scope atomicity/spec drift noted for W4-B. |

## Review standards

- A reviewer never edits code.
- `FAIL` requires a bounded remediation pass and a focused re-review.
- A `BLOCKER` is a boundary, determinism, data-integrity, or canonical-contract
  violation, not a style preference.
- Evidence must include build, tests, dependency guard, and the lane being
  clean.
- The fifth W1-B commit is the requested hardening pass; the package spec's
  "at most four" was a planning guideline, not a correctness limit.

| W3-C/D | 3 | 1607 | `@oracle` | PASS WITH WARNINGS | Movement kernel, collision adapter, and deterministic A* merged at `8efc305d`; path-length and arrival-collision rules handed to W4-G. |
| W4-D | 3 | 1641 | `@oracle` | FAIL → re-review | Occupancy leak, journal watermark, tick wedge, map-scoped queries, and per-zone RNG hardening in flight. |
| W6-B | 4 | 1406 | `@oracle` | FAIL | Character worker stops persisting live state after the first save; version bookkeeping plus queue/transaction hardening in flight. |

| W4-D | 3 | 1641 | `@oracle` | FAIL → PASS | Occupancy demote/reuse, journal watermark, tick abort, map-scoped queries, and per-zone RNG merged at `44b4fd62`; W-N1/W-N2 are W4-E entry conditions. |
| W5-C | 3 | 1926 | `@oracle` | PASS WITH WARNINGS | Framing, versioning, handshake, and first `.cbs` product build merged at `7aab1fd8`. Follow-up W5-C2: protocol-error receive path, option/schema validation, channel policy, frozen hash. |
| W6-B | 5 | 2252 | `@oracle` | FAIL → PASS | Versioned saves, queue/due priorities, MaxConcurrentSaves, outbox backoff, corrupt-doc guards, ambient savepoints, VerifyAsync Result, advisory unlock merged at `617e27fe`. W6-C/D covered. Warnings: test asserts unavailable for a constraint violation; Pump dispatch is dictionary-order. |
| W6-B Postgres | — | 10 skipped | `@oracle` | follow-up | `CRYBITS_REQUIRE_POSTGRES=1 ./eng/gates.sh` is mandatory before W7-H; unverified: jsonb, timestamptz, advisory lock, SQLSTATE 23505, filtered Live index, savepoint recovery. |
| W4-E | 4 | 2335 | `@oracle` | PASS WITH WARNINGS → PASS | Boundary seam, registry binding, scoped invalidation, context validation, hazard list merged at `2356595b`. Follow-ups for W4-F: success-path-only boundary/abort reset, hazard ordering, tick/content/random agreement. |
| W5-D | 6 | 2581 | `@oracle` | FAIL ×2 → PASS | KnownMask decode tolerance, keyframe-authoritative alias apply, atomic Apply, and keyframe/update rejection merged at `5eaf2d6f`. Follow-ups for W8-A: drop unknown bodies, alias order, stale-keyframe test. |
| W5-F | 5 | 2363 | `@oracle` | FAIL | Snapshot channel unsendable: .NET 11 RC2 exposes no QUIC datagrams. ADR-039 moves snapshots to a coalesced reliable stream; timeout/close-reason/error-mapping fixes also required. |
| W2-F | 6 | 2656 | `@oracle` | FAIL → PASS | Total diagnostics, path confinement, byte-neutral strict mode, atomic output, flag-mask decode merged at `cc5a0204`. Risks recorded: six write-only sections, font pages not catalog assets, symlink confinement, per-section >64 MiB messaging. |
| W5-C2 | 2 | 2339 | `@oracle` | FAIL → PASS | Terminal peer rejection in every state, close-origin tracking, `CloseAfterSend`, bounded/sanitized detail, fatal-only `FromFrame` merged at `828715aa`. Warnings for W7-B: auth-refusal late-call path and `IsTerminal` must still send a Reject payload. |
| W4-F | 4 | 2869 | `@oracle` | FAIL → PASS | Whole-tick rejection accumulation, Reset clears commands, spatial reconciliation, duplicate-key rejection, remover-drift guard, buffer-identity guard merged at `bbd1b956`. Two doc wording follow-ups ride in W4-G. |
| W5-F rework | 6 | 2741 | `@oracle` | FAIL → PASS | Coalesced reliable snapshot lane, capability flag, timeout/close-reason/error mapping, bound LocalAddress, PEM preference merged at `0b62611f`. ADR-039a records one-payload-per-snapshot and forbids fragmentation over the lane. |
| W8-A | 6 | 3054 | `@oracle` | FAIL ×2 → PASS | Per-tick prediction (ADR-040a), keyframe recovery closure, UI-safe event mirrors, monotonic clear, ReplicaReset merged at `2682abec`. Follow-up: held-direction duplicate admission parity in W8-C. |
| W4-H | 4 | 3294 | `@oracle` | FAIL → PASS | Equipment-aware level-up, no-op guards, reservation/shop boundaries merged at `d837c684`. |
| W2-H/I | 7 | 3345 | `@oracle` | FAIL → PASS | Base-UI preservation, republishable audio, text report hash, gRPC size limits, watch/GC/retry/lineage fixes merged at `3ba63476`. Unverified until CI runs `CRYBITS_REQUIRE_POSTGRES=1`: migrations, text report hash, serializable promote. |
| W4-I | 6 | 3414 | `@oracle` | FAIL → PASS | AI/spawning/ground items/chat merged at `94d42987`. |
| W4-J/K | 5 | 3498 | `@oracle` | FAIL → PASS | Party/trade/snapshots merged at `5e17fb25`. |
| W7-A | 9 | 3632 | `@oracle` | FAIL ×3 → PASS | Server composition/sessions/auth/host merged at `35c55c11`. |
| W4-L | 4 | 3651 | `@oracle` | FAIL → PASS | Span-over-temporary hasher fix and action-abort hardening merged at `1810bd1d`. Follow-ups for W10-B: name-sensitivity and abort tests, replay config completeness, structural rejections. |
| W5-H | 5 | 3821 | `@oracle` | PASS WITH WARNINGS → PASS | Gameplay wire schema merged at `c861834c`. |
| W7-E | 5 | 3891 | `@oracle` | FAIL → PASS | Retired aliases, single observer-state handoff, keyframe-on-zone-change, keyed party visibility merged at `302ebe48`. W7-F conditions: per-tick key index reuse, alias lifetime budget/recovery decision. |
| W8-D/E | 5 | 3851 | `@oracle` | review in flight | Rendering seam and backends. |
| W7-F | 11 | 4261 | `@oracle` | FAIL ×2 → PASS | Cached-keyframe replay (no pacing ProtocolError), commit-point stamp, invariant quarantine, alias-exhaustion policy, decode adapter merged at `a3196b27`. Follow-ups for W7-H: release sessions on every zone builder; drop stale-zone keyframe requests. |
| W8-F | 5 | 4152 | `@oracle` | FAIL → PASS | Channel eviction token, `Song` disposal, owner-thread device work, strict parsing, focus-flip merged at `b257b991`. Follow-ups: owner-thread assertions and off-thread prepare are unasserted. |
| W7-G | 6 | 4318 | `@oracle` | PASS WITH WARNINGS → PASS | Explicit edges, `_applied` lock, digest handling, startup budget, schema assertion, derived masks, observer removal merged at `6cf867d1`; watcher-start test race fixed at `59b9ea77`. ADR-058 accepts the transitive compiler/native assets. |
| W8-G | 6 | 4399 | `@oracle` | FAIL → re-review | Theme keys, viewport seam, ticker, HUD relayout, test isolation hardened. |
| W9-A | 7 | 4564 | `@oracle` | FAIL → PASS | Grouped-stroke log (every edit retained), publish serialization, cached diffs, validation generation guard merged at `96e3c216`. |
| W10-B | 6 | 4493 | `@oracle` | PASS WITH WARNINGS → PASS | Seed normalization, payload logging, potion/expiry corpus, parser/config tests merged at `8259b447`; fingerprint `2e32c261…`. ADR-059 records the corpus home and coverage limits. |
| W7-H | 6 | 4606 | `@oracle` | FAIL → PASS | Drain projection cache (thread-safe), single metric, slow-client recovery, single-use lifecycle, framed rejections merged at `a66b1fa5`. W7-J entry conditions recorded. |
| W9-B | 6 | 4655 | `@oracle` | FAIL ×2 → PASS | Spawn/NPC guards, erase resolution, pan carry, detach subscription, palette cells, sequence rollback, whole-draft scan, attribute-mirror merge merged at `3226c3aa`. |
| W8-H | 6 | 4690 | `@oracle` | FAIL → PASS | Online login, keyframe bulk recovery, content activation, cache pinning, reconnect, chat sequence merged at `2e46c191`. Residual: online local-player key needs a W8-A amendment. |
| W9-C | 5 | 4681 | `@oracle` | FAIL → merged | Tab/kind map and bogus palette rule fixed at `1bf0443e`; merged at `af9fb5ec` with a pending re-verification. |
| W7-J | 7 | 4804 | `@oracle` | FAIL ×2 → merged | Event accumulation/fan-out, production zone layout, multi-client convergence, fail-closed private/party/trade chat merged at `bf00f674`. Warnings: local-player key (W8-A amendment), party-changed/global-chat/rejection owners (W7-I). |
