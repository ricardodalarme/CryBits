# W5-C2 — Handshake Rejection, Option Validation, and Channel Policy

**Branch:** `feat/w5-c2-handshake-hardening` · **Worktree:** `.slim/worktrees/w5-c2-handshake-hardening`

## Scope

- `src/CryBits.Protocol/Handshake/**`
- `src/CryBits.Protocol/Versioning/**`
- `src/CryBits.Protocol/Errors/**`
- `tests/CryBits.Protocol.Tests/Handshake/**`

W5-C must be merged. Do not edit the solution, props, packages, docs, or other
projects.

## Fixes (from W5-C review)

1. **Protocol-error receive path.** Add `AcceptProtocolError` to both client and
   server state machines. It records the reason, closes once, and returns a
   terminal step. A peer rejection must never be converted into a synthesized
   `InvalidState`.
2. **Option validation.** `ClientHandshakeOptions` and `ServerHandshakeOptions`
   reject `SchemaHash == ContentHash.Empty` and `Version.Major == 0`.
   `ClientHandshake.AcceptServerHello` rejects an empty session token and
   zero tick/snapshot rates. `AcceptZoneReady` rejects an empty zone id.
3. **Local guards vs peer errors.** `RequestSnapshot`/`RequestCommand` are local
   controls; misuse must not fabricate a peer-facing `ProtocolError` and close
   the session. Throw a local `InvalidOperationException` (or return a
   non-terminating "not ready" result); reserve close-on-violation for the
   `Accept*` family.
4. **Domain error naming.** Rename the domain type
   `CryBits.Protocol.Errors.ProtocolError` to `ProtocolRejection` to remove the
   collision with the generated wire message. Keep `ProtocolErrorCode` and
   `FromMessage` projection. Record the decision in the package notes.
5. **Frozen schema identity.** Add a test asserting the product
   `ProtocolSchema.Hash` equals the current `b30b13e2…9a58` value; a future
   schema/canonicalizer change must update it deliberately.
6. **Channel policy.** Document and test that `FrameCodec` preserves the channel
   byte and `MessageChannels.Of(id)` is the declared channel. The transport edge
   (W5-F) must enforce `SendOptions.Channel == FrameHeader.Channel`; add the
   rule to the W5-F spec follow-up note.
7. **Sequence boundary.** Fix the `FrameSequence.Next` remark/boundary: the last
   hand-out value is `uint.MaxValue - 1`, and `MaxValue` throws.
8. **Partial input.** Document that `TruncatedHeader`/`TruncatedPayload` mean
   "read more bytes"; everything else is fatal. Add a `ReadFirst` failure test
   asserting `BytesConsumed == 0`.
9. **Auth error state.** Setting a non-zero `AuthResult.ErrorCode` must also set
   `Error` so close logging is not silent; preserve the raw peer code in
   `Detail` when mapping `ProtocolError.FromMessage`.
10. **Peer detail logging.** Sanitize/never log peer `ProtocolError.Detail`
    verbatim; document the rule for W7.

## Tests

- `AcceptProtocolError` from every pre-Active state on both machines; reason
  preserved; close idempotent.
- Invalid options (empty hash, major 0), zero ServerHello rates/token, empty
  ZoneReady.
- RequestSnapshot/Command local misuse does not emit a peer error.
- Frozen schema hash, channel table mapping, sequence boundary, ReadFirst
  consumption, auth-error state, redaction.
- Full handshake still passes.

## Acceptance

```bash
dotnet build src/CryBits.Protocol/CryBits.Protocol.csproj -c Debug --nologo
dotnet test tests/CryBits.Protocol.Tests/CryBits.Protocol.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commit

`fix(protocol): close handshake rejection and option gaps` (`Refs: W5-C2`).
