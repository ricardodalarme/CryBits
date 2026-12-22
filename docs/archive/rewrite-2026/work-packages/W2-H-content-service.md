# W2-H/I — Content Store, gRPC Service, Client, and CLI

**Branch:** `feat/w2-h-content-service` · **Worktree:** `.slim/worktrees/w2-h-content-service`

## Scope

Create `CryBits.Content.Store`, `CryBits.Content.Service.Contracts`,
`CryBits.Content.Service`, `CryBits.Content.Client`, and `CryBits.Content.Cli`
(orchestrator scaffolds projects/solution/packages), plus tests.

W2-G, W2-F, and W6-B must be merged first. Do not edit the solution, props,
packages, docs, or other projects.

## W2-H — Store

`Content.Store` references Core/Content/Content.Format; no gRPC/EF types in its
abstractions.

```csharp
public interface IContentBundleStore
{
    Task<Result<ContentHash>> PutAsync(ContentRevision revision, ReadOnlyMemory<byte> bundle, CancellationToken ct);
    Task<Result<ReadOnlyMemory<byte>>> GetAsync(ContentRevision revision, CancellationToken ct);
    Task<bool> ExistsAsync(ContentRevision revision, CancellationToken ct);
    Task<Result> DeleteAsync(ContentRevision revision, CancellationToken ct);
}
```

- Filesystem/object-store implementation: `bundles/<revision>.cbz`,
  `assets/<sha256>`; content-addressed, immutable, no overwrites with different
  bytes.
- Verify bundle hash/schema on put; reject mismatch.
- Retention/GC: keep live + parents + N recent; never delete referenced assets.
- `IContentRevisionRepository` metadata is implemented by the content service
  database (PostgreSQL), not by the game persistence store.

## W2-H — gRPC contracts

`Content.Service.Contracts` holds `.proto` files and generated clients/servers:

- `Workspaces`: Open(baseRevision), Get, SaveDraft, Diff, Validate.
- `Assets`: Has(hash), Upload(stream), Download(hash).
- `Revisions`: List, Get, Publish, Promote, Rollback, Watch.
- `Validation`: ValidateDraft, GetReport.
- `Auth`: metadata token; roles `ContentEditor`, `ContentPublisher`,
  `ContentAdmin`.
- Errors: stable `ContentServiceError` codes (`not_found`, `conflict`,
  `validation_failed`, `unauthorized`, `hash_mismatch`, `unavailable`).

Rules:

- Tooling traffic is separate from the game protocol; no gameplay messages.
- Upload/download are streaming with size limits and SHA-256 verification.
- Watch streams live-revision changes.
- Contracts are versioned (`content.v1`).

## W2-H — Service

`Content.Service` (ASP.NET Core/gRPC host):

- PostgreSQL content database: workspaces, revisions, audit, live pointer.
- Workspace storage: base revision + draft documents; optimistic concurrency by
  base revision.
- Validation: run `ContentValidator` on the draft; return report.
- Publish: validate -> compile (W2-F) -> upload assets -> store bundle ->
  revision `Validated`.
- Promote: authorized publisher -> atomically archive old `Live`, mark new
  `Live`, update pointer, audit. One Live at all times.
- Rollback: promote a previous revision; no file surgery.
- Audit: who/when/parent/validation report hash.
- Auth/roles; no game-session access; content DB separate from game DB.
- Health/metrics/logging.

## W2-I — Client and CLI

`Content.Client`:

- gRPC client with token/roles, retry/backoff, streaming upload/download,
  revision watch, workspace sync.
- No server/game/protocol references.

`Content.Cli` (Spectre.Console.Cli or equivalent):

- `content validate <path>`, `content build <path>`, `content publish`,
  `content promote <revision>`, `content rollback <revision>`,
  `content list`, `content watch`.
- DI, exit codes, structured output; no static globals.
- CI uses `validate`/`build`; publishers use `publish`/`promote`.

## Tests

- Store: put/get/exists/delete, hash/schema verification, dedupe, retention,
  missing/corrupt bundle, concurrent put of same revision.
- Service integration (Testcontainers PostgreSQL + temp store): workspace open/
  save/diff/validate, publish/promote/rollback, single-Live, audit, auth roles,
  conflict on stale base, failed validation leaves previous live.
- gRPC: streaming upload/download, hash mismatch, watch, error mapping.
- Client: sync/watch/retry, token handling.
- CLI: validate/build/publish/promote/rollback exit codes, no server needed for
  validate/build.
- Architecture: store/contracts/service/client boundaries; no game protocol/
  simulation/persistence references.

## Acceptance

```bash
dotnet build src/CryBits.Content.Service/CryBits.Content.Service.csproj -c Debug --nologo
dotnet test tests/CryBits.Content.Tests/CryBits.Content.Service.Tests.csproj -c Debug --nologo
dotnet build CryBits.slnx -c Debug --nologo
```

## Commits

1. `feat(content): add bundle store and revision metadata`
2. `feat(content): add grpc content contracts and service`
3. `feat(content): add content client and cli`
4. `test(content): add publish promote rollback coverage`

Each body references `Refs: W2-H` or `W2-I`.
