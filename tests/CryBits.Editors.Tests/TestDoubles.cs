using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Content.Workspace.Diffs;
using CryBits.Content.Workspace.Documents;
using CryBits.Content.Workspace.Editing;
using CryBits.Content.Workspace.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editors.Services;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Xunit;

namespace CryBits.Editors.Tests;

/// <summary>Deterministic editor fixtures.</summary>
internal static class EditorTestData
{
    /// <summary>The revision every fixture base snapshot reports.</summary>
    public static readonly ContentRevision BaseRevision =
        new(Guid.Parse("c0c0c0c0-c0c0-c0c0-c0c0-c0c0c0c0c0c0"));

    /// <summary>A second revision used as a newer live base.</summary>
    public static readonly ContentRevision OtherRevision =
        new(Guid.Parse("d0d0d0d0-d0d0-d0d0-d0d0-d0d0d0d0d0d0"));

    /// <summary>The localization key staged by the default edit.</summary>
    public static readonly LocalizationKey Key = new("item.test.name");

    /// <summary>The identity of the fixture map.</summary>
    public static readonly MapId MapId = new(Guid.Parse("77777777-0000-0000-0000-00000000000a"));

    /// <summary>The identity of the fixture map zone.</summary>
    public static readonly ZoneId ZoneId = new(Guid.Parse("88888888-0000-0000-0000-00000000000c"));

    /// <summary>The identity of the fixture tileset texture.</summary>
    public static readonly AssetId TextureId = new(Guid.Parse("66666666-0000-0000-0000-000000000008"));

    /// <summary>The identity of the fixture icon and NPC sprite.</summary>
    public static readonly AssetId IconId = new(Guid.Parse("66666666-0000-0000-0000-000000000009"));

    /// <summary>The identity of the fixture class.</summary>
    public static readonly ContentId<ClassDefinition> ClassId =
        new(Guid.Parse("11111111-0000-0000-0000-000000000001"));

    /// <summary>The identity of the fixture item.</summary>
    public static readonly ContentId<ItemDefinition> ItemId =
        new(Guid.Parse("22222222-0000-0000-0000-000000000002"));

    /// <summary>The identity of the fixture NPC.</summary>
    public static readonly ContentId<NpcDefinition> NpcId =
        new(Guid.Parse("33333333-0000-0000-0000-000000000003"));

    /// <summary>The identity of the fixture shop.</summary>
    public static readonly ContentId<ShopDefinition> ShopId =
        new(Guid.Parse("44444444-0000-0000-0000-000000000004"));

    /// <summary>The identity of the fixture tileset.</summary>
    public static readonly ContentId<TilesetDefinition> TilesetId =
        new(Guid.Parse("55555555-0000-0000-0000-000000000005"));

    /// <summary>A localization key for the fixture map name.</summary>
    public static readonly LocalizationKey MapNameKey = new("map.test.name");

    /// <summary>An empty but revision-bearing base snapshot.</summary>
    public static ContentSnapshot EmptyBase() => ContentSnapshot.Empty.WithRevision(BaseRevision);

    /// <summary>A revision-bearing snapshot with one paintable map.</summary>
    public static ContentSnapshot MapBase()
    {
        var definition = new MapDefinition
        {
            Id = MapId,
            Zone = ZoneId,
            Name = MapNameKey,
            Bounds = new TileRect(0, 0, 64, 64),
            Environment = MapEnvironment.Default,
            AssetPalette = [TextureId],
            Revision = 1,
        };
        var localization = new LocalizationSet(
            ImmutableDictionary<string, LocalizationCatalog>.Empty.Add(
                "en",
                new LocalizationCatalog(
                    "en",
                    ImmutableDictionary<LocalizationKey, string>.Empty.Add(MapNameKey, "Test Map"))),
            "en");
        var assets = new AssetCatalog(
        [
            new AssetDescriptor(
                TextureId,
                AssetKind.Texture,
                ContentHash.FromUtf8("tileset"),
                256,
                256,
                0,
                0,
                0),
        ]);

        return new ContentSnapshot(
            BaseRevision,
            ContentSchemaVersion.Current,
            DefinitionSet.Empty,
            new MapCatalog([new MapContent(definition, ImmutableDictionary<ChunkCoord, MapChunk>.Empty)]),
            assets,
            GameRules.Default,
            localization);
    }

    /// <summary>A revision-bearing snapshot with one class, item, NPC, shop, tileset, and map.</summary>
    public static ContentSnapshot DefinitionBase()
    {
        var map = MapBase();
        var classDefinition = new ClassDefinition
        {
            Id = ClassId,
            Name = new LocalizationKey("class.test.name"),
            Sprite = TextureId,
            AllowedGenders = Gender.Unisex,
            BaseStats = new StatBlock(1, 2, 3, 4, 5),
            BaseVitals = new Vitals(10, 5, 10, 5),
            StartMap = MapId,
            StartPosition = new TilePosition(1, 1),
            StartDirection = Direction.Down,
        };
        var item = new ItemDefinition
        {
            Id = ItemId,
            Name = new LocalizationKey("item.test.name"),
            Icon = IconId,
            Kind = ItemKind.Consumable,
            Stackable = true,
            MaxStack = 10,
            Price = 5,
            Modifiers = [new AttributeModifier(AttributeKind.Strength, 1)],
            PotionEffects = [new PotionEffect(VitalKind.Hp, 5, 0)],
        };
        var npc = new NpcDefinition
        {
            Id = NpcId,
            Name = new LocalizationKey("npc.test.name"),
            Sprite = IconId,
            Behavior = NpcBehavior.Idle,
            Stats = new StatBlock(1, 1, 1, 1, 1),
            Vitals = new Vitals(5, 0, 5, 0),
            AggroRangeTiles = 2,
            MovementSpeed = 1,
            Dialogue = new LocalizationKey("npc.test.dialogue"),
            Shop = ShopId,
            RespawnSeconds = 10,
            Drops = [new LootEntry(ItemId, 500, 1, 1)],
        };
        var shop = new ShopDefinition
        {
            Id = ShopId,
            Name = new LocalizationKey("shop.test.name"),
            Items = [new ShopItem(ItemId, 5, 2)],
        };
        var tileset = new TilesetDefinition
        {
            Id = TilesetId,
            Name = new LocalizationKey("tileset.test.name"),
            Texture = TextureId,
            TileWidth = 32,
            TileHeight = 32,
            Tiles = [new TilesetTile(0, 0, 0, 32, 32, false, TileFlags.None)],
        };
        var assets = new AssetCatalog(
        [
            .. map.Assets.Items,
            new AssetDescriptor(
                IconId,
                AssetKind.Texture,
                ContentHash.FromUtf8("icon"),
                32,
                32,
                0,
                0,
                0),
        ]);

        var definitions = new DefinitionSet(
            new DefinitionCatalog<ClassDefinition>([classDefinition]),
            new DefinitionCatalog<ItemDefinition>([item]),
            new DefinitionCatalog<NpcDefinition>([npc]),
            new DefinitionCatalog<ShopDefinition>([shop]),
            new DefinitionCatalog<TilesetDefinition>([tileset]));

        var localization = new LocalizationSet(
            ImmutableDictionary<string, LocalizationCatalog>.Empty.Add(
                "en",
                new LocalizationCatalog(
                    "en",
                    ImmutableDictionary<LocalizationKey, string>.Empty
                        .Add(MapNameKey, "Test Map")
                        .Add(new LocalizationKey("class.test.name"), "Warrior")
                        .Add(new LocalizationKey("item.test.name"), "Potion")
                        .Add(new LocalizationKey("npc.test.name"), "Rat")
                        .Add(new LocalizationKey("shop.test.name"), "Shop")
                        .Add(new LocalizationKey("tileset.test.name"), "Tiles")
                        .Add(new LocalizationKey("npc.test.dialogue"), "Squeak"))),
            "en");

        return new ContentSnapshot(
            BaseRevision,
            ContentSchemaVersion.Current,
            definitions,
            map.Maps,
            assets,
            GameRules.Default,
            localization);
    }

    /// <summary>Creates a ground tile edit on the fixture map.</summary>
    /// <param name="localIndex">The chunk-local tile index.</param>
    /// <returns>The typed edit.</returns>
    public static WorkspaceEdit TileEdit(int localIndex) =>
        new SetTileEdit(
            MapId,
            new ChunkCoord(0, 0),
            MapTileLayer.Ground,
            localIndex,
            new MapTile(0, (ushort)(localIndex + 1), 0, TileFlags.None));

    /// <summary>A base snapshot that already contains the default localization entry.</summary>
    public static ContentSnapshot LocalizationBase() =>
        new(
            BaseRevision,
            ContentSchemaVersion.Current,
            DefinitionSet.Empty,
            MapCatalog.Empty,
            AssetCatalog.Empty,
            GameRules.Default,
            new LocalizationSet(
                ImmutableDictionary<string, LocalizationCatalog>.Empty.Add(
                    "en",
                    new LocalizationCatalog(
                        "en",
                        ImmutableDictionary<LocalizationKey, string>.Empty.Add(Key, "Sword"))),
                "en"));

    /// <summary>A localization edit that is valid against an empty base.</summary>
    public static WorkspaceEdit LocalizationEdit() =>
        new SetLocalizationEdit("en", Key, "Sword");

    /// <summary>The shell options used by tests.</summary>
    public static EditorShellOptions Options() => new()
    {
        ServiceAddress = "http://localhost:5180",
        AuditIdentity = "test-editor",
    };
}

/// <summary>A recording content service gateway that never contacts a server.</summary>
internal sealed class FakeContentServiceGateway : IContentServiceGateway
{
    private int _publishedSequence;

    /// <summary>The snapshot returned by <see cref="OpenBaseAsync"/>.</summary>
    public ContentSnapshot BaseSnapshot { get; set; } = EditorTestData.EmptyBase();

    /// <summary>The current live revision. Publish never changes it.</summary>
    public ContentRevision LiveRevision { get; set; } = EditorTestData.BaseRevision;

    /// <summary>The published records, newest last.</summary>
    public List<EditorRevisionRecord> Published { get; } = [];

    /// <summary>The revision records returned by the list operation.</summary>
    public List<EditorRevisionRecord> Revisions { get; } = [];

    /// <summary>The edits supplied by the last publish.</summary>
    public IReadOnlyList<WorkspaceEdit> LastEdits { get; private set; } = [];

    /// <summary>The asset hashes supplied by the last publish.</summary>
    public IReadOnlyList<CryBits.Core.Hashing.ContentHash> LastAssetHashes { get; private set; } = [];

    /// <summary>Throws a conflict from the next publish.</summary>
    public bool ConflictOnPublish { get; set; }

    /// <summary>Throws a compile failure from the next publish.</summary>
    public bool FailPublish { get; set; }

    /// <summary>Throws a service validation failure from the next publish.</summary>
    public bool FailPublishValidation { get; set; }

    /// <summary>The service diagnostics returned with a publish or validation failure.</summary>
    public ImmutableArray<Diagnostic> ServiceDiagnostics { get; set; } = [];

    /// <summary>An optional gate the next publish waits on before completing.</summary>
    public TaskCompletionSource? PublishGate { get; set; }

    /// <summary>Completes when a publish call has entered the gateway, before the gate is awaited.</summary>
    public TaskCompletionSource PublishEntered { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The number of publish calls the gateway received.</summary>
    public int PublishCalls { get; private set; }

    /// <summary>The number of asset payloads that had been uploaded when the publish call arrived.</summary>
    public int UploadsAtPublishCall { get; private set; }

    /// <summary>Throws from the next promote.</summary>
    public bool FailPromote { get; set; }

    /// <summary>Throws from the next rollback.</summary>
    public bool FailRollback { get; set; }

    /// <summary>Throws from the next open.</summary>
    public bool FailOpen { get; set; }

    /// <summary>Whether every asset query reports the payload as stored.</summary>
    public bool TreatAssetsAsStored { get; set; } = true;

    /// <summary>Content hashes that are explicitly absent from the service.</summary>
    public HashSet<CryBits.Core.Hashing.ContentHash> MissingAssets { get; } = [];

    /// <summary>The payloads streamed to the service, in upload order.</summary>
    public List<(CryBits.Core.Hashing.ContentHash Hash, byte[] Bytes)> UploadedAssets { get; } = [];

    /// <summary>The number of asset queries the gateway received.</summary>
    public int AssetQueryCalls { get; private set; }

    /// <summary>Throws from the next asset upload.</summary>
    public bool FailAssetUpload { get; set; }

    /// <summary>Throws from the next asset query.</summary>
    public bool FailAssetQuery { get; set; }

    /// <inheritdoc />
    public Task<ContentSnapshot> OpenBaseAsync(ContentRevision revision, CancellationToken ct = default) =>
        FailOpen
            ? Task.FromException<ContentSnapshot>(
                new EditorContentServiceException("unavailable", "The service is unavailable."))
            : Task.FromResult(BaseSnapshot);

    /// <inheritdoc />
    public async Task<EditorPublishReceipt> PublishDraftAsync(
        ContentRevision baseRevision,
        ContentRevision candidateRevision,
        IReadOnlyList<WorkspaceEdit> edits,
        IReadOnlyList<CryBits.Core.Hashing.ContentHash> assetHashes,
        CancellationToken ct = default)
    {
        PublishCalls++;
        UploadsAtPublishCall = UploadedAssets.Count;
        PublishEntered.TrySetResult();
        LastEdits = edits;
        LastAssetHashes = assetHashes;

        if (PublishGate is not null)
        {
            await PublishGate.Task.WaitAsync(ct).ConfigureAwait(false);
        }

        if (ConflictOnPublish)
        {
            throw new EditorContentConflictException("The workspace base is stale.");
        }

        if (FailPublishValidation)
        {
            throw new EditorContentValidationException(
                "The service validation found blocking errors.",
                ServiceDiagnostics);
        }

        if (FailPublish)
        {
            throw new EditorContentServiceException("validation_failed", "The candidate failed to compile.");
        }

        _publishedSequence++;
        var revision = candidateRevision.IsEmpty
            ? new ContentRevision(Guid.Parse(FormattableString.Invariant($"aaaaaaaa-0000-0000-0000-{_publishedSequence:D12}")))
            : candidateRevision;
        var record = new EditorRevisionRecord(
            revision,
            baseRevision,
            "Validated",
            FormattableString.Invariant($"report-{_publishedSequence}"),
            "test-editor",
            "2026-01-01T00:00:00Z",
            false);
        Published.Add(record);
        return new EditorPublishReceipt(record, ServiceDiagnostics);
    }

    /// <inheritdoc />
    public Task<bool> HasAssetAsync(CryBits.Core.Hashing.ContentHash hash, CancellationToken ct = default)
    {
        AssetQueryCalls++;
        if (FailAssetQuery)
        {
            return Task.FromException<bool>(
                new EditorContentServiceException("unavailable", "The asset query failed."));
        }

        return Task.FromResult(TreatAssetsAsStored && !MissingAssets.Contains(hash));
    }

    /// <inheritdoc />
    public async Task UploadAssetAsync(
        CryBits.Core.Hashing.ContentHash hash,
        Stream content,
        CancellationToken ct = default)
    {
        if (FailAssetUpload)
        {
            throw new EditorContentServiceException("unavailable", "The asset upload failed.");
        }

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct).ConfigureAwait(false);
        UploadedAssets.Add((hash, buffer.ToArray()));
        MissingAssets.Remove(hash);
    }

    /// <inheritdoc />
    public Task<EditorRevisionRecord> PromoteAsync(ContentRevision revision, CancellationToken ct = default)
    {
        if (FailPromote)
        {
            return Task.FromException<EditorRevisionRecord>(
                new EditorContentServiceException("conflict", "The revision is not validated."));
        }

        LiveRevision = revision;
        return Task.FromResult(
            new EditorRevisionRecord(
                revision,
                EditorTestData.BaseRevision,
                "Live",
                "report-promoted",
                "test-editor",
                "2026-01-01T00:00:01Z",
                true));
    }

    /// <inheritdoc />
    public Task<EditorRevisionRecord> RollbackAsync(ContentRevision revision, CancellationToken ct = default)
    {
        if (FailRollback)
        {
            return Task.FromException<EditorRevisionRecord>(
                new EditorContentServiceException("not_found", "The revision does not exist."));
        }

        LiveRevision = revision;
        return Task.FromResult(
            new EditorRevisionRecord(
                revision,
                EditorTestData.BaseRevision,
                "Live",
                "report-rollback",
                "test-editor",
                "2026-01-01T00:00:02Z",
                true));
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<EditorRevisionRecord>> ListRevisionsAsync(
        int limit,
        CancellationToken ct = default)
    {
        if (Revisions.Count == 0)
        {
            Revisions.AddRange(Published);
            if (Revisions.Count == 0)
            {
                Revisions.Add(
                    new EditorRevisionRecord(
                        LiveRevision,
                        ContentRevision.Empty,
                        "Live",
                        "report-live",
                        "test-editor",
                        "2026-01-01T00:00:00Z",
                        true));
            }
        }

        return Task.FromResult<IReadOnlyList<EditorRevisionRecord>>(Revisions);
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }
}

/// <summary>Opens real sessions over the fake gateway's base snapshot.</summary>
internal sealed class FakeEditorSessionFactory : IEditorWorkspaceSessionFactory
{
    private readonly IContentServiceGateway _gateway;
    private readonly IAssetPayloadStore _payloads;

    /// <summary>Creates the factory.</summary>
    /// <param name="gateway">The gateway the session uses for publish operations.</param>
    /// <param name="payloads">
    /// The payload store the session uploads from, or <see langword="null"/> for a store owned by the fake.
    /// </param>
    public FakeEditorSessionFactory(IContentServiceGateway gateway, IAssetPayloadStore? payloads = null)
    {
        _gateway = gateway;
        _payloads = payloads ?? new EditorAssetPayloadStore();
    }

    /// <summary>The payload store the opened sessions share.</summary>
    public IAssetPayloadStore Payloads => _payloads;

    /// <summary>The number of open calls.</summary>
    public int Opens { get; private set; }

    /// <inheritdoc />
    public async Task<IEditorWorkspaceSession> OpenAsync(
        ContentRevision baseRevision,
        CancellationToken ct = default)
    {
        Opens++;
        var snapshot = await _gateway.OpenBaseAsync(baseRevision, ct).ConfigureAwait(false);
        return new EditorWorkspaceSession(snapshot, _gateway, "test-editor", _payloads);
    }
}

/// <summary>A recording dialog port.</summary>
internal sealed class FakeEditorDialogs : IEditorDialogs
{
    /// <summary>The blocking errors shown, in order.</summary>
    public List<(string Title, string Message)> Errors { get; } = [];

    /// <summary>The confirmation prompts shown, in order.</summary>
    public List<(string Title, string Message)> Confirmations { get; } = [];

    /// <summary>The answer returned by <see cref="ConfirmAsync"/>.</summary>
    public bool ConfirmResult { get; set; } = true;

    /// <inheritdoc />
    public Task ShowBlockingErrorAsync(string title, string message, CancellationToken ct = default)
    {
        Errors.Add((title, message));
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<bool> ConfirmAsync(string title, string message, CancellationToken ct = default)
    {
        Confirmations.Add((title, message));
        return Task.FromResult(ConfirmResult);
    }

    /// <summary>The folder returned by <see cref="PickFolderAsync"/>.</summary>
    public string? Folder { get; set; }

    /// <inheritdoc />
    public Task<string?> PickFolderAsync(string title, CancellationToken ct = default) => Task.FromResult(Folder);
}

/// <summary>A recording low-level transport for gateway policy tests.</summary>
internal sealed class FakeContentServiceTransport : IContentServiceTransport
{
    /// <summary>The records returned when the caller asks for the live revision.</summary>
    public List<EditorRevisionRecord> LiveRecords { get; } = [];

    /// <summary>The records returned by a general list operation.</summary>
    public List<EditorRevisionRecord> Records { get; } = [];

    /// <summary>The bytes written by <see cref="DownloadBundleAsync"/>.</summary>
    public byte[] BundleBytes { get; set; } = [];

    /// <summary>The diagnostics returned by <see cref="ValidateDraftAsync"/>.</summary>
    public ImmutableArray<Diagnostic> Diagnostics { get; set; } = [];

    /// <summary>Queued validation reports; each call dequeues one before falling back to <see cref="Diagnostics"/>.</summary>
    public Queue<ImmutableArray<Diagnostic>> ValidationReports { get; } = new();

    /// <summary>The workspace identity returned by <see cref="OpenWorkspaceAsync"/>.</summary>
    public Guid WorkspaceId { get; set; } = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001");

    /// <summary>The record returned by <see cref="PublishAsync"/>.</summary>
    public EditorRevisionRecord? PublishRecord { get; set; }

    /// <summary>Whether <see cref="PublishAsync"/> throws a conflict.</summary>
    public bool ConflictOnPublish { get; set; }

    /// <summary>Whether <see cref="PublishAsync"/> throws a validation failure.</summary>
    public bool ValidationFailedOnPublish { get; set; }

    /// <summary>An optional gate the next publish waits on.</summary>
    public TaskCompletionSource? PublishGate { get; set; }

    /// <summary>The number of publish calls.</summary>
    public int PublishCalls { get; private set; }

    /// <summary>The last base revision opened.</summary>
    public ContentRevision LastOpenBase { get; private set; }

    /// <summary>The last edits saved.</summary>
    public IReadOnlyList<WorkspaceEdit> LastEdits { get; private set; } = [];

    /// <summary>The payloads streamed through the transport.</summary>
    public List<(CryBits.Core.Hashing.ContentHash Hash, byte[] Bytes)> UploadedAssets { get; } = [];

    /// <summary>Whether an asset query reports the payload as stored.</summary>
    public bool AssetsStored { get; set; }

    /// <summary>Whether an asset upload throws.</summary>
    public bool FailAssetUpload { get; set; }

    /// <inheritdoc />
    public Task<IReadOnlyList<EditorRevisionRecord>> ListRevisionsAsync(
        int limit,
        bool liveOnly,
        CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<EditorRevisionRecord>>(
            (liveOnly ? LiveRecords : Records).Take(limit).ToArray());

    /// <inheritdoc />
    public Task DownloadBundleAsync(
        ContentRevision revision,
        Stream destination,
        CancellationToken ct = default) =>
        destination.WriteAsync(BundleBytes, ct).AsTask();

    /// <inheritdoc />
    public Task<Guid> OpenWorkspaceAsync(ContentRevision baseRevision, CancellationToken ct = default)
    {
        LastOpenBase = baseRevision;
        return Task.FromResult(WorkspaceId);
    }

    /// <inheritdoc />
    public Task SaveDraftAsync(
        Guid workspaceId,
        ContentRevision baseRevision,
        IReadOnlyList<WorkspaceEdit> edits,
        IReadOnlyList<CryBits.Core.Hashing.ContentHash> assetHashes,
        CancellationToken ct = default)
    {
        LastEdits = edits;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task<ImmutableArray<Diagnostic>> ValidateDraftAsync(
        Guid workspaceId,
        CancellationToken ct = default) =>
        Task.FromResult(ValidationReports.Count > 0 ? ValidationReports.Dequeue() : Diagnostics);

    /// <inheritdoc />
    public Task<bool> HasAssetAsync(CryBits.Core.Hashing.ContentHash hash, CancellationToken ct = default) =>
        Task.FromResult(AssetsStored);

    /// <inheritdoc />
    public async Task UploadAssetAsync(
        CryBits.Core.Hashing.ContentHash hash,
        Stream content,
        CancellationToken ct = default)
    {
        if (FailAssetUpload)
        {
            throw new EditorTransportException("unavailable", "The asset upload failed.");
        }

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct).ConfigureAwait(false);
        UploadedAssets.Add((hash, buffer.ToArray()));
        AssetsStored = true;
    }

    /// <inheritdoc />
    public async Task<EditorRevisionRecord> PublishAsync(
        Guid workspaceId,
        ContentRevision candidateRevision,
        CancellationToken ct = default)
    {
        PublishCalls++;
        if (PublishGate is not null)
        {
            await PublishGate.Task.WaitAsync(ct).ConfigureAwait(false);
        }

        if (ConflictOnPublish)
        {
            throw new EditorTransportException("conflict", "The workspace base is stale.");
        }

        if (ValidationFailedOnPublish)
        {
            throw new EditorTransportException("validation_failed", "The service rejected the draft.");
        }

        return PublishRecord ?? new EditorRevisionRecord(
            candidateRevision.IsEmpty ? EditorTestData.OtherRevision : candidateRevision,
            EditorTestData.BaseRevision,
            "Validated",
            "report-test",
            "test-editor",
            "2026-01-01T00:00:00Z",
            false);
    }

    /// <inheritdoc />
    public Task<EditorRevisionRecord> PromoteAsync(ContentRevision revision, CancellationToken ct = default) =>
        Task.FromResult(new EditorRevisionRecord(revision, ContentRevision.Empty, "Live", "report-test", "test-editor", "2026-01-01T00:00:00Z", true));

    /// <inheritdoc />
    public Task<EditorRevisionRecord> RollbackAsync(ContentRevision revision, CancellationToken ct = default) =>
        Task.FromResult(new EditorRevisionRecord(revision, ContentRevision.Empty, "Live", "report-test", "test-editor", "2026-01-01T00:00:00Z", true));

    /// <inheritdoc />
    public void Dispose()
    {
    }
}

/// <summary>A session factory that returns one prepared session.</summary>
internal sealed class FixedEditorSessionFactory : IEditorWorkspaceSessionFactory
{
    private readonly IEditorWorkspaceSession _session;

    /// <summary>Creates the factory.</summary>
    /// <param name="session">The session to return.</param>
    public FixedEditorSessionFactory(IEditorWorkspaceSession session) => _session = session;

    /// <inheritdoc />
    public Task<IEditorWorkspaceSession> OpenAsync(
        ContentRevision baseRevision,
        CancellationToken ct = default) =>
        Task.FromResult(_session);
}

/// <summary>A session whose validation calls are sequenced for supersede tests.</summary>
internal sealed class SequencedValidationSession : IEditorWorkspaceSession
{
    private readonly EditorWorkspaceSession _inner;
    private readonly WorkspaceValidationResult _invalid;
    private readonly WorkspaceValidationResult _valid;
    private int _calls;

    /// <summary>Creates the session.</summary>
    /// <param name="inner">The real session that owns edits and diagnostics.</param>
    /// <param name="invalid">The result of the slow, superseded pass.</param>
    /// <param name="valid">The result of the newest pass.</param>
    public SequencedValidationSession(
        EditorWorkspaceSession inner,
        WorkspaceValidationResult invalid,
        WorkspaceValidationResult valid)
    {
        _inner = inner;
        _invalid = invalid;
        _valid = valid;
    }

    /// <summary>Completes when the slow, superseded validation has started.</summary>
    public TaskCompletionSource FirstSlowValidationStarted { get; } =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <inheritdoc />
    public ContentRevision BaseRevision => _inner.BaseRevision;

    /// <inheritdoc />
    public ContentRevision DraftRevision => _inner.DraftRevision;

    /// <inheritdoc />
    public bool HasChanges => _inner.HasChanges;

    /// <inheritdoc />
    public bool CanUndo => _inner.CanUndo;

    /// <inheritdoc />
    public bool CanRedo => _inner.CanRedo;

    /// <inheritdoc />
    public IReadOnlyList<DocumentPath> DirtyDocuments => _inner.DirtyDocuments;

    /// <inheritdoc />
    public string AuditIdentity => _inner.AuditIdentity;

    /// <inheritdoc />
    public event EventHandler? StateChanged
    {
        add => _inner.StateChanged += value;
        remove => _inner.StateChanged -= value;
    }

    /// <inheritdoc />
    public void Apply(WorkspaceEdit edit, bool coalesceWithPrevious = false) =>
        _inner.Apply(edit, coalesceWithPrevious);

    /// <inheritdoc />
    public void Undo() => _inner.Undo();

    /// <inheritdoc />
    public void Redo() => _inner.Redo();

    /// <inheritdoc />
    public void RevertAll() => _inner.RevertAll();

    /// <inheritdoc />
    public WorkspaceDiff Diff() => _inner.Diff();

    /// <inheritdoc />
    public bool TryGetDraftSnapshot([NotNullWhen(true)] out ContentSnapshot? snapshot) =>
        _inner.TryGetDraftSnapshot(out snapshot);

    /// <inheritdoc />
    public async Task<WorkspaceValidationResult> ValidateAsync(CancellationToken ct = default)
    {
        var call = Interlocked.Increment(ref _calls);
        if (call == 2)
        {
            FirstSlowValidationStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
            return _invalid;
        }

        return call == 1 ? _valid : _valid;
    }

    /// <inheritdoc />
    public bool TryResolveDiagnostic(Diagnostic diagnostic, out DocumentPath path) =>
        _inner.TryResolveDiagnostic(diagnostic, out path);

    /// <inheritdoc />
    public Task<EditorPublishResult> PublishAsync(CancellationToken ct = default) =>
        _inner.PublishAsync(ct);

    /// <inheritdoc />
    public Task<EditorRevisionActionResult> PromoteAsync(
        ContentRevision revision,
        CancellationToken ct = default) =>
        _inner.PromoteAsync(revision, ct);

    /// <inheritdoc />
    public Task<EditorRevisionActionResult> RollbackAsync(
        ContentRevision revision,
        CancellationToken ct = default) =>
        _inner.RollbackAsync(revision, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<EditorRevisionRecord>> ListRevisionsAsync(
        int limit,
        CancellationToken ct = default) =>
        _inner.ListRevisionsAsync(limit, ct);

    /// <inheritdoc />
    public void Dispose() => _inner.Dispose();
}

/// <summary>
/// A session whose first validation pass is gated so a test can interleave a newer request.
/// </summary>
/// <remarks>
/// Call one is the open-time pass and delegates straight through. Call two waits for <see cref="Gate"/>
/// and returns the stale result, call three and later return the current result. The gate is released
/// by the test, so the stale pass finishes and its result is handed back to the caller before the newer
/// request starts.
/// </remarks>
internal sealed class GatedValidationSession : IEditorWorkspaceSession
{
    private readonly EditorWorkspaceSession _inner;
    private readonly WorkspaceValidationResult _stale;
    private readonly WorkspaceValidationResult _current;
    private int _calls;

    /// <summary>Creates the session.</summary>
    /// <param name="inner">The real session that owns edits and diagnostics.</param>
    /// <param name="stale">The result of the gated, superseded pass.</param>
    /// <param name="current">The result of the newest pass.</param>
    public GatedValidationSession(
        EditorWorkspaceSession inner,
        WorkspaceValidationResult stale,
        WorkspaceValidationResult current)
    {
        _inner = inner;
        _stale = stale;
        _current = current;
    }

    /// <summary>Released by the test to let the gated pass finish.</summary>
    public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The number of validation calls received.</summary>
    public int Calls => Volatile.Read(ref _calls);

    /// <inheritdoc />
    public ContentRevision BaseRevision => _inner.BaseRevision;

    /// <inheritdoc />
    public ContentRevision DraftRevision => _inner.DraftRevision;

    /// <inheritdoc />
    public bool HasChanges => _inner.HasChanges;

    /// <inheritdoc />
    public bool CanUndo => _inner.CanUndo;

    /// <inheritdoc />
    public bool CanRedo => _inner.CanRedo;

    /// <inheritdoc />
    public IReadOnlyList<DocumentPath> DirtyDocuments => _inner.DirtyDocuments;

    /// <inheritdoc />
    public string AuditIdentity => _inner.AuditIdentity;

    /// <inheritdoc />
    public event EventHandler? StateChanged
    {
        add => _inner.StateChanged += value;
        remove => _inner.StateChanged -= value;
    }

    /// <inheritdoc />
    public void Apply(WorkspaceEdit edit, bool coalesceWithPrevious = false) =>
        _inner.Apply(edit, coalesceWithPrevious);

    /// <inheritdoc />
    public void Undo() => _inner.Undo();

    /// <inheritdoc />
    public void Redo() => _inner.Redo();

    /// <inheritdoc />
    public void RevertAll() => _inner.RevertAll();

    /// <inheritdoc />
    public WorkspaceDiff Diff() => _inner.Diff();

    /// <inheritdoc />
    public bool TryGetDraftSnapshot([NotNullWhen(true)] out ContentSnapshot? snapshot) =>
        _inner.TryGetDraftSnapshot(out snapshot);

    /// <inheritdoc />
    public async Task<WorkspaceValidationResult> ValidateAsync(CancellationToken ct = default)
    {
        var call = Interlocked.Increment(ref _calls);
        if (call == 1)
        {
            return await _inner.ValidateAsync(ct).ConfigureAwait(false);
        }

        if (call == 2)
        {
            await Gate.Task.ConfigureAwait(false);
            return _stale;
        }

        return _current;
    }

    /// <inheritdoc />
    public bool TryResolveDiagnostic(Diagnostic diagnostic, out DocumentPath path) =>
        _inner.TryResolveDiagnostic(diagnostic, out path);

    /// <inheritdoc />
    public Task<EditorPublishResult> PublishAsync(CancellationToken ct = default) =>
        _inner.PublishAsync(ct);

    /// <inheritdoc />
    public Task<EditorRevisionActionResult> PromoteAsync(
        ContentRevision revision,
        CancellationToken ct = default) =>
        _inner.PromoteAsync(revision, ct);

    /// <inheritdoc />
    public Task<EditorRevisionActionResult> RollbackAsync(
        ContentRevision revision,
        CancellationToken ct = default) =>
        _inner.RollbackAsync(revision, ct);

    /// <inheritdoc />
    public Task<IReadOnlyList<EditorRevisionRecord>> ListRevisionsAsync(
        int limit,
        CancellationToken ct = default) =>
        _inner.ListRevisionsAsync(limit, ct);

    /// <inheritdoc />
    public void Dispose() => _inner.Dispose();
}

/// <summary>
/// A synchronization context that queues continuations until the test runs them.
/// </summary>
/// <remarks>
/// The shell applies a validation result on the context it captured when the pass started. Queueing the
/// continuations lets a test start a newer pass before the older one's continuation runs, which is the
/// exact window a stale result could leak through.
/// </remarks>
internal sealed class ManualSynchronizationContext : SynchronizationContext
{
    private readonly Queue<(SendOrPostCallback Callback, object? State)> _queue = new();

    /// <summary>The number of queued continuations.</summary>
    public int Count
    {
        get
        {
            lock (_queue)
            {
                return _queue.Count;
            }
        }
    }

    /// <inheritdoc />
    public override void Post(SendOrPostCallback d, object? state)
    {
        lock (_queue)
        {
            _queue.Enqueue((d, state));
        }
    }

    /// <summary>Runs exactly one queued continuation.</summary>
    /// <returns><see langword="false"/> when the queue was empty.</returns>
    public bool RunNext()
    {
        (SendOrPostCallback Callback, object? State) item;
        lock (_queue)
        {
            if (_queue.Count == 0)
            {
                return false;
            }

            item = _queue.Dequeue();
        }

        item.Callback(item.State);
        return true;
    }

    /// <summary>Runs queued continuations until the condition holds.</summary>
    /// <param name="condition">The completion condition.</param>
    /// <param name="timeout">The maximum wait.</param>
    public void RunUntil(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline)
            {
                Assert.Fail("The condition was not satisfied before the timeout.");
            }

            if (!RunNext())
            {
                Thread.Sleep(1);
            }
        }
    }

    /// <summary>Runs queued continuations until the queue is empty.</summary>
    /// <param name="timeout">The maximum wait.</param>
    public void Drain(TimeSpan timeout)
    {
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (Count > 0)
        {
            if (Environment.TickCount64 > deadline)
            {
                Assert.Fail("The queued continuations did not drain before the timeout.");
            }

            RunNext();
        }
    }
}
