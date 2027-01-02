using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Diffs;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Pipeline.Workspace.Validation;
using CryBits.Content.Rules;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Ui.Dialogs;
using CryBits.Editor.Ui.Dialogs.Picking;
using CryBits.Editor.Workspace;
using Nox.Avalonia;

namespace CryBits.Editor.Tests;

/// <summary>Deterministic editor fixtures.</summary>
internal static class EditorTestData
{
    /// <summary>A new empty game folder for a workspace to stand on, deleted when the tests end.</summary>
    public static ProjectFolder Folder()
    {
        var path = Directory.CreateTempSubdirectory("crybits-editor-").FullName;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => TestFolders.Delete(path);
        return ProjectFolder.CreateEmpty(path);
    }

    /// <summary>A session over <see cref="EmptyBase"/> that saves into memory.</summary>
    public static ProjectSession Session() => new(EmptyBase(), new FakeContentStore());

    /// <summary>The revision every fixture base snapshot reports.</summary>
    public static readonly ContentRevision BaseRevision = new(Guid.Parse("c0c0c0c0-c0c0-c0c0-c0c0-c0c0c0c0c0c0"));

    /// <summary>A second revision used as a newer live base.</summary>
    public static readonly ContentRevision OtherRevision = new(Guid.Parse("d0d0d0d0-d0d0-d0d0-d0d0-d0d0d0d0d0d0"));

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
    public static readonly ContentId<ClassDefinition> ClassId = new(Guid.Parse("11111111-0000-0000-0000-000000000001"));

    /// <summary>The identity of the fixture item.</summary>
    public static readonly ContentId<ItemDefinition> ItemId = new(Guid.Parse("22222222-0000-0000-0000-000000000002"));

    /// <summary>The identity of the fixture NPC.</summary>
    public static readonly ContentId<NpcDefinition> NpcId = new(Guid.Parse("33333333-0000-0000-0000-000000000003"));

    /// <summary>The identity of the fixture shop.</summary>
    public static readonly ContentId<ShopDefinition> ShopId = new(Guid.Parse("44444444-0000-0000-0000-000000000004"));

    /// <summary>The identity of the fixture tileset.</summary>
    public static readonly ContentId<TilesetDefinition> TilesetId = new(
        Guid.Parse("55555555-0000-0000-0000-000000000005")
    );

    /// <summary>A localization key for the fixture map name.</summary>
    public static readonly LocalizationKey MapNameKey = new("map.test.name");

    /// <summary>An empty but revision-bearing base snapshot.</summary>
    public static ContentSnapshot EmptyBase() => ContentSnapshot.Empty.WithRevision(BaseRevision);

    /// <summary>A revision-bearing snapshot with one paintable map.</summary>
    public static ContentSnapshot MapBase()
    {
        var definition = new MapDefinition
        {
            Layers = MapLayer.Defaults,
            Id = MapId,
            Zone = ZoneId,
            Name = MapNameKey,
            Bounds = new TileRect(0, 0, 64, 64),
            Environment = MapEnvironment.Default,
            AssetPalette = [AssetId.Empty, TextureId],
            Revision = 1,
        };
        var localization = new LocalizationSet(
            ImmutableDictionary<string, LocalizationCatalog>.Empty.Add(
                "en",
                new LocalizationCatalog(
                    "en",
                    ImmutableDictionary<LocalizationKey, string>.Empty.Add(MapNameKey, "Test Map")
                )
            ),
            "en"
        );
        var assets = new AssetCatalog([
            new AssetDescriptor(TextureId, AssetKind.Texture, ContentHash.FromUtf8("tileset"), 256, 256, 0, 0, 0),
        ]);

        return new ContentSnapshot(
            BaseRevision,
            ContentSchemaVersion.Current,
            DefinitionSet.Empty,
            new MapCatalog([new MapContent(definition, [])]),
            assets,
            GameRules.Default,
            localization
        );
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
            Effects = [new HealEffect(5)],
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
        var assets = new AssetCatalog([
            .. map.Assets.Items,
            new AssetDescriptor(IconId, AssetKind.Texture, ContentHash.FromUtf8("icon"), 32, 32, 0, 0, 0),
        ]);

        var definitions = new DefinitionSet(
            new DefinitionCatalog<ClassDefinition>([classDefinition]),
            new DefinitionCatalog<ItemDefinition>([item]),
            new DefinitionCatalog<NpcDefinition>([npc]),
            new DefinitionCatalog<ShopDefinition>([shop]),
            new DefinitionCatalog<TilesetDefinition>([tileset])
        );

        var localization = new LocalizationSet(
            ImmutableDictionary<string, LocalizationCatalog>.Empty.Add(
                "en",
                new LocalizationCatalog(
                    "en",
                    ImmutableDictionary<LocalizationKey, string>
                        .Empty.Add(MapNameKey, "Test Map")
                        .Add(new LocalizationKey("class.test.name"), "Warrior")
                        .Add(new LocalizationKey("item.test.name"), "Potion")
                        .Add(new LocalizationKey("npc.test.name"), "Rat")
                        .Add(new LocalizationKey("shop.test.name"), "Shop")
                        .Add(new LocalizationKey("tileset.test.name"), "Tiles")
                        .Add(new LocalizationKey("npc.test.dialogue"), "Squeak")
                )
            ),
            "en"
        );

        return new ContentSnapshot(
            BaseRevision,
            ContentSchemaVersion.Current,
            definitions,
            map.Maps,
            assets,
            GameRules.Default,
            localization
        );
    }

    /// <summary>Creates a ground tile edit on the fixture map.</summary>
    /// <param name="localIndex">The chunk-local tile index.</param>
    /// <returns>The typed edit.</returns>
    public static WorkspaceEdit TileEdit(int localIndex) =>
        new SetTileEdit(
            MapId,
            new ChunkCoord(0, 0),
            MapLayer.Defaults[0].Id,
            localIndex,
            new MapTile(1, (ushort)(localIndex + 1), 0, TileFlags.None)
        );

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
                    new LocalizationCatalog("en", ImmutableDictionary<LocalizationKey, string>.Empty.Add(Key, "Sword"))
                ),
                "en"
            )
        );

    /// <summary>A localization edit that is valid against an empty base.</summary>
    public static WorkspaceEdit LocalizationEdit() => new SetLocalizationEdit("en", Key, "Sword");

    /// <summary>The shell options used by tests.</summary>
    public static EditorShellOptions Options() => new() { };
}

/// <summary>A store that keeps every saved draft in memory.</summary>
internal sealed class FakeContentStore : IContentStore
{
    /// <summary>The content a test opens.</summary>
    public ContentSnapshot BaseSnapshot { get; set; } = EditorTestData.EmptyBase();

    /// <summary>The drafts written, newest last.</summary>
    public List<ContentSnapshot> Saved { get; } = [];

    /// <summary>Refuses the next save as an outside change.</summary>
    public bool Conflict { get; set; }

    /// <summary>Refuses the next save as unwritable.</summary>
    public bool Fail { get; set; }

    /// <summary>An optional gate the next save waits on.</summary>
    public TaskCompletionSource? SaveGate { get; set; }

    /// <summary>Completes when a save has started.</summary>
    public TaskCompletionSource SaveEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The number of saves asked for.</summary>
    public int SaveCalls { get; private set; }

    /// <inheritdoc />
    public void Save(ContentSnapshot draft)
    {
        SaveCalls++;
        SaveEntered.TrySetResult();
        SaveGate?.Task.Wait();

        if (Conflict)
        {
            throw new ContentConflictException("The content changed outside the editor.");
        }

        if (Fail)
        {
            throw new ContentStoreException("The content cannot be written.");
        }

        Saved.Add(draft);
    }
}

/// <summary>A recording dialog port.</summary>
internal sealed class FakeEditorDialogs : IEditorDialogs
{
    /// <summary>The blocking errors shown, in order.</summary>
    public List<(string Title, string Message)> Errors { get; } = [];

    /// <summary>The confirmation prompts shown, in order.</summary>
    public List<(string Title, string Message)> Confirmations { get; } = [];

    /// <summary>Whether questions are answered "yes".</summary>
    public bool ConfirmResult { get; set; } = true;

    /// <inheritdoc />
    public TileSource? Tiles { get; set; }

    /// <summary>The cell clicked in the next "pick on map" dialog.</summary>
    public (MapId Map, TilePosition Tile)? Click { get; set; }

    /// <summary>The folder returned by <see cref="PickFolderAsync"/>.</summary>
    public string? Folder { get; set; }

    /// <summary>The identity chosen in the next picker.</summary>
    public string? Pick { get; set; }

    /// <summary>What the last picker offered.</summary>
    public IReadOnlyList<PickerItem> Offered { get; private set; } = [];

    /// <inheritdoc />
    public async Task<TResult> ShowAsync<TResult>(EditorDialog<TResult> dialog, CancellationToken ct = default)
    {
        if (dialog is MessageDialog { IsError: true } error)
        {
            Errors.Add((error.Title, error.Message));
            return dialog.Cancelled;
        }

        Confirmations.Add((dialog.Title, dialog.Summary));
        if (dialog is PickerDialog shown)
        {
            Offered = shown.Items;
        }

        switch (dialog)
        {
            case TilePickDialog tiles when Click is { } click:
                for (var index = 0; index < tiles.MapNames.Count && tiles.Accepted?.Map != click.Map; index++)
                {
                    tiles.MapIndex = index;
                }

                tiles.BuildFrame(640, 400);
                var at = tiles.Viewport.TileToScreen(click.Tile);
                tiles.SelectTile((int)at.X + 2, (int)at.Y + 2);
                dialog.Choose(DialogResult.Primary);
                break;
            case NewProjectDialog project when Folder is not null:
                project.Folder = Folder;
                dialog.Choose(DialogResult.Primary);
                break;
            case PickerDialog picker when Pick is not null:
                picker.Selected = picker.Items.Single(item => item.Id == Pick);
                dialog.Choose(DialogResult.Primary);
                break;
            default:
                if (!ConfirmResult)
                {
                    return dialog.Cancelled;
                }

                dialog.Choose(dialog is UnsavedChangesDialog ? DialogResult.Tertiary : DialogResult.Primary);
                break;
        }

        return await dialog.Answer.WaitAsync(ct).ConfigureAwait(true);
    }

    /// <inheritdoc />
    public Task<string?> PickFolderAsync(string title, CancellationToken ct = default) => Task.FromResult(Folder);
}

/// <summary>A session whose validation calls are sequenced for supersede tests.</summary>
internal sealed class SequencedValidationSession : IProjectSession
{
    public ContentVocabulary Vocabulary => ContentVocabulary.BuiltIn;

    private readonly ProjectSession _inner;
    private readonly WorkspaceValidationResult _invalid;
    private readonly WorkspaceValidationResult _valid;
    private int _calls;

    /// <summary>Creates the session.</summary>
    /// <param name="inner">The real session that owns edits and diagnostics.</param>
    /// <param name="invalid">The result of the slow, superseded pass.</param>
    /// <param name="valid">The result of the newest pass.</param>
    public SequencedValidationSession(
        ProjectSession inner,
        WorkspaceValidationResult invalid,
        WorkspaceValidationResult valid
    )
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
    public event EventHandler? StateChanged
    {
        add => _inner.StateChanged += value;
        remove => _inner.StateChanged -= value;
    }

    /// <inheritdoc />
    public void Apply(WorkspaceEdit edit, bool coalesceWithPrevious = false) =>
        _inner.Apply(edit, coalesceWithPrevious);

    /// <inheritdoc />
    public void ApplyAll(IReadOnlyList<WorkspaceEdit> edits, bool coalesceWithPrevious = false) =>
        _inner.ApplyAll(edits, coalesceWithPrevious);

    /// <inheritdoc />
    public void Undo() => _inner.Undo();

    /// <inheritdoc />
    public void Redo() => _inner.Redo();

    /// <inheritdoc />
    public IDisposable BeginUndoGroup() => _inner.BeginUndoGroup();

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
    public Task<SaveResult> SaveAsync(CancellationToken ct = default) => _inner.SaveAsync(ct);

    /// <inheritdoc />
    public void ReplaceAssets(AssetCatalog assets) => _inner.ReplaceAssets(assets);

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
internal sealed class GatedValidationSession : IProjectSession
{
    public ContentVocabulary Vocabulary => ContentVocabulary.BuiltIn;

    private readonly ProjectSession _inner;
    private readonly WorkspaceValidationResult _stale;
    private readonly WorkspaceValidationResult _current;
    private int _calls;

    /// <summary>Creates the session.</summary>
    /// <param name="inner">The real session that owns edits and diagnostics.</param>
    /// <param name="stale">The result of the gated, superseded pass.</param>
    /// <param name="current">The result of the newest pass.</param>
    public GatedValidationSession(
        ProjectSession inner,
        WorkspaceValidationResult stale,
        WorkspaceValidationResult current
    )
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
    public event EventHandler? StateChanged
    {
        add => _inner.StateChanged += value;
        remove => _inner.StateChanged -= value;
    }

    /// <inheritdoc />
    public void Apply(WorkspaceEdit edit, bool coalesceWithPrevious = false) =>
        _inner.Apply(edit, coalesceWithPrevious);

    /// <inheritdoc />
    public void ApplyAll(IReadOnlyList<WorkspaceEdit> edits, bool coalesceWithPrevious = false) =>
        _inner.ApplyAll(edits, coalesceWithPrevious);

    /// <inheritdoc />
    public void Undo() => _inner.Undo();

    /// <inheritdoc />
    public void Redo() => _inner.Redo();

    /// <inheritdoc />
    public IDisposable BeginUndoGroup() => _inner.BeginUndoGroup();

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
    public Task<SaveResult> SaveAsync(CancellationToken ct = default) => _inner.SaveAsync(ct);

    /// <inheritdoc />
    public void ReplaceAssets(AssetCatalog assets) => _inner.ReplaceAssets(assets);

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
