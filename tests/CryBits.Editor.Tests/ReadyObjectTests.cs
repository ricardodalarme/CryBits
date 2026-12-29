using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Maps;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Validation;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Tests;

/// <summary>Ready-made objects placed in the editor must be valid and come back from the project folder.</summary>
public sealed class ReadyObjectTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Theory]
    [InlineData(ReadyObjectKind.Chest)]
    [InlineData(ReadyObjectKind.DailyChest)]
    [InlineData(ReadyObjectKind.SharedChest)]
    [InlineData(ReadyObjectKind.Sign)]
    [InlineData(ReadyObjectKind.Spikes)]
    [InlineData(ReadyObjectKind.LockedDoor)]
    [InlineData(ReadyObjectKind.Lever)]
    [InlineData(ReadyObjectKind.Gate)]
    [InlineData(ReadyObjectKind.Welcome)]
    [InlineData(ReadyObjectKind.Teleporter)]
    [InlineData(ReadyObjectKind.Rest)]
    [InlineData(ReadyObjectKind.RespawnShrine)]
    [InlineData(ReadyObjectKind.Pickup)]
    [InlineData(ReadyObjectKind.PressurePlate)]
    [InlineData(ReadyObjectKind.QuestBoard)]
    [InlineData(ReadyObjectKind.MonsterGate)]
    [InlineData(ReadyObjectKind.Ladder)]
    [InlineData(ReadyObjectKind.HiddenPassage)]
    public async Task An_object_is_placed_saved_and_removed_without_leaving_text_keys_behind(ReadyObjectKind kind)
    {
        var snapshot = EditorProjects.Open(_game).Snapshot;
        var events = snapshot.Definitions.Events.Items.Count;
        var placed = snapshot.Maps.Items[0].Definition.Events.Length;
        var warnings = ContentValidator.Validate(snapshot).Diagnostics.Count;
        var textKeys = LocalizationEntryCount();
        var tile = new TilePosition(2, 2);
        var form = new ReadyObject(kind)
        {
            Item = snapshot.Definitions.Items.Items[0].Id,
            Text = "Hello there.",
            Switch = "north gate",
            Seconds = 15,
            Quest = snapshot.Definitions.Quests.Items[0].Id,
            TargetMap = snapshot.Maps.Items[0].Definition.Id,
            TargetPosition = new TilePosition(5, 5),
        };

        await Save(content =>
        {
            var (edits, problem) = ReadyObjects.Place(content, content.Maps.Items[0].Definition, tile, form);
            Assert.Null(problem);
            return edits;
        });

        Assert.Equal(events + 1, Events());
        Assert.Equal(placed + 1, Placed());
        Assert.Equal(warnings, Problems());

        await Save(content => ReadyObjects.Remove(content, content.Maps.Items[0].Definition, tile));

        Assert.Equal(events, Events());
        Assert.Equal(placed, Placed());
        Assert.Equal(textKeys, LocalizationEntryCount());
    }

    [Fact]
    public async Task A_gathering_spot_is_placed_as_a_spot_and_removed_without_leaving_anything()
    {
        var snapshot = EditorProjects.Open(_game).Snapshot;
        var (npcs, spots) = (snapshot.Definitions.Npcs.Count, snapshot.Definitions.GatheringSpots.Count);
        var warnings = ContentValidator.Validate(snapshot).Diagnostics.Count;
        var textKeys = LocalizationEntryCount();
        var tile = new TilePosition(2, 2);
        var form = new ReadyObject(ReadyObjectKind.GatheringSpot)
        {
            Item = snapshot.Definitions.Items.Items[0].Id,
            Amount = 2,
            Seconds = 15,
            Text = "Berry bush",
            Picture = snapshot.Definitions.Npcs.Items[0].Sprite,
        };

        await Save(content =>
        {
            var (edits, problem) = ReadyObjects.Place(content, content.Maps.Items[0].Definition, tile, form);
            Assert.Null(problem);
            return edits;
        });

        var placed = EditorProjects.Open(_game).Snapshot;
        var npc = ReadyObjects.GatheringSpotAt(placed, placed.Maps.Items[0].Definition, tile);
        Assert.NotNull(npc);
        var spot = placed.Definitions.GatheringSpots.Get(npc.Gathering!.Value);
        Assert.Equal((form.Item, 2, 15), (spot.Results[0].Item, spot.Results[0].Amount, spot.BackSeconds));
        Assert.Equal(warnings, ContentValidator.Validate(placed).Diagnostics.Count);

        await Save(content => ReadyObjects.Remove(content, content.Maps.Items[0].Definition, tile));

        var removed = EditorProjects.Open(_game).Snapshot;
        Assert.Equal((npcs, spots), (removed.Definitions.Npcs.Count, removed.Definitions.GatheringSpots.Count));
        Assert.Null(ReadyObjects.GatheringSpotAt(removed, removed.Maps.Items[0].Definition, tile));
        Assert.Equal(textKeys, LocalizationEntryCount());
    }

    [Fact]
    public async Task A_renamed_object_can_be_placed_again_and_outlives_its_copies()
    {
        var tile = new TilePosition(2, 2);
        await Save(content =>
            ReadyObjects
                .Place(content, content.Maps.Items[0].Definition, tile, new ReadyObject(ReadyObjectKind.Sign))
                .Edits
        );
        var placement = Assert.Single(EditorProjects.Open(_game).Snapshot.Maps.Items[0].Definition.Events, placed =>
            ReadyObjects.Covers(placed, tile)
        );
        await Save(content =>
        {
            var name = content.Definitions.Events.Get(placement.Event).Name;
            return [new SetLocalizationEdit(content.Localization.FallbackLocale, name, "Village notice")];
        });

        var second = new TilePosition(3, 2);
        await Save(content =>
            ReadyObjects
                .Place(
                    content,
                    content.Maps.Items[0].Definition,
                    second,
                    new ReadyObject(ReadyObjectKind.MyObject) { Event = placement.Event }
                )
                .Edits
        );
        var events = Events();

        await Save(content => ReadyObjects.Remove(content, content.Maps.Items[0].Definition, tile));
        await Save(content => ReadyObjects.Remove(content, content.Maps.Items[0].Definition, second));

        Assert.Equal(events, Events());
    }

    [Fact]
    public async Task A_beginner_places_a_locked_chest_and_its_key_without_opening_a_command_list()
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        using var editor = new MapEditorViewModel();
        editor.AttachSession(session);

        // Step 1: pick Pickup, choose the key item (item 0), place it at (2, 2).
        editor.ActiveTool = MapToolKind.Object;
        editor.Objects.KindIndex = (int)ReadyObjectKind.Pickup;
        editor.Objects.ItemIndex = 0;
        editor.Objects.Seconds = 45;
        Assert.True(editor.Objects.Place(new TilePosition(2, 2)), editor.Status);

        // Step 2: pick Chest, choose the reward item (item 1) and the key item (key choice 1 = item 0), place at (3, 2).
        editor.Objects.KindIndex = (int)ReadyObjectKind.Chest;
        editor.Objects.ItemIndex = 1;
        editor.Objects.KeyIndex = 1;
        Assert.True(editor.Objects.Place(new TilePosition(3, 2)), editor.Status);

        var saved = await session.SaveAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SaveOutcome.Saved, saved.Outcome);

        var reopened = EditorProjects.Open(_game).Snapshot;
        Assert.DoesNotContain(ContentValidator.Validate(reopened).Diagnostics, static d =>
            d.Severity == Core.Diagnostics.DiagnosticSeverity.Error
        );

        var map = reopened.Maps.Items[0].Definition;
        var keyEvent = reopened.Definitions.Events.Get(
            map.Events.Single(e => e.Position == new TilePosition(2, 2)).Event
        );
        var chestEvent = reopened.Definitions.Events.Get(
            map.Events.Single(e => e.Position == new TilePosition(3, 2)).Event
        );

        Assert.Equal(2, keyEvent.Pages.Length);
        Assert.Equal(EventTrigger.Enter, keyEvent.Pages[0].Trigger);
        Assert.Equal(3, chestEvent.Pages.Length);
        var keyCondition = Assert.Single(chestEvent.Pages[1].Conditions.OfType<HasItemCondition>());
        var pickedItem = Assert.Single(
            keyEvent.Pages[0].Commands.OfType<EffectsCommand>().Single().Effects.OfType<GiveItemEffect>()
        );
        Assert.Equal(pickedItem.Item, keyCondition.Item);
    }

    [Fact]
    public void The_form_hides_every_field_that_a_kind_ignores()
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        using var editor = new MapEditorViewModel();
        editor.AttachSession(session);

        editor.Objects.KindIndex = (int)ReadyObjectKind.Sign;
        Assert.False(editor.Objects.ShowsItem);
        Assert.False(editor.Objects.ShowsKey);
        Assert.False(editor.Objects.ShowsAmount);
        Assert.False(editor.Objects.ShowsSeconds);
        Assert.False(editor.Objects.ShowsTarget);
        Assert.False(editor.Objects.ShowsSwitch);
        Assert.True(editor.Objects.ShowsText);
        Assert.True(editor.Objects.ShowsPicture);
        Assert.False(editor.Objects.ShowsPictureAfter);

        editor.Objects.KindIndex = (int)ReadyObjectKind.Spikes;
        Assert.False(editor.Objects.ShowsItem);
        Assert.True(editor.Objects.ShowsAmount);
        Assert.Equal("Damage", editor.Objects.AmountLabel);
        Assert.False(editor.Objects.ShowsText);
        Assert.False(editor.Objects.ShowsPictureAfter);

        editor.Objects.KindIndex = (int)ReadyObjectKind.Teleporter;
        Assert.True(editor.Objects.ShowsTarget);
        Assert.False(editor.Objects.ShowsItem);
        Assert.False(editor.Objects.ShowsAmount);
        Assert.False(editor.Objects.ShowsText);
        Assert.False(editor.Objects.ShowsPictureAfter);

        editor.Objects.KindIndex = (int)ReadyObjectKind.Welcome;
        Assert.True(editor.Objects.ShowsItem);
        Assert.True(editor.Objects.ShowsAmount);
        Assert.True(editor.Objects.ShowsText);
        Assert.False(editor.Objects.ShowsPicture);
        Assert.False(editor.Objects.ShowsPictureAfter);

        editor.Objects.KindIndex = (int)ReadyObjectKind.Pickup;
        Assert.True(editor.Objects.ShowsItem);
        Assert.False(editor.Objects.ShowsKey);
        Assert.True(editor.Objects.ShowsAmount);
        Assert.True(editor.Objects.ShowsSeconds);
        Assert.True(editor.Objects.ShowsPicture);
        Assert.False(editor.Objects.ShowsPictureAfter);
    }

    [Fact]
    public void A_chest_without_content_and_a_self_teleporter_are_refused()
    {
        var content = EditorProjects.Open(_game).Snapshot;
        var map = content.Maps.Items[0].Definition;

        var (chestEdits, chestProblem) = ReadyObjects.Place(
            content,
            map,
            new TilePosition(2, 2),
            new ReadyObject(ReadyObjectKind.Chest)
        );
        Assert.Empty(chestEdits);
        Assert.NotNull(chestProblem);

        var (warpEdits, warpProblem) = ReadyObjects.Place(
            content,
            map,
            new TilePosition(2, 2),
            new ReadyObject(ReadyObjectKind.Teleporter) { TargetMap = map.Id, TargetPosition = new TilePosition(2, 2) }
        );
        Assert.Empty(warpEdits);
        Assert.NotNull(warpProblem);
    }

    [Fact]
    public void A_teleporter_to_a_tile_nobody_can_stand_on_is_refused()
    {
        var content = EditorProjects.Open(_game).Snapshot;
        var map = content.Maps.Items[0].Definition;
        var places = Enumerable
            .Range(0, 100)
            .Select(index =>
                ReadyObjects.Place(
                    content,
                    map,
                    new TilePosition(2, 2),
                    new ReadyObject(ReadyObjectKind.Teleporter)
                    {
                        TargetMap = map.Id,
                        TargetPosition = new TilePosition(index % 10, index / 10),
                    }
                )
            )
            .ToList();

        Assert.Contains(places, placed => placed.Problem == "Choose a destination tile nothing blocks.");
    }

    [Fact]
    public void The_object_tool_places_one_per_click_and_removes_the_selected_one()
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        using var editor = new MapEditorViewModel();
        editor.AttachSession(session);
        _ = editor.Canvas.BuildFrame(640, 480);
        editor.ActiveTool = MapToolKind.Object;
        editor.Objects.KindIndex = (int)ReadyObjectKind.Sign;

        Assert.True(editor.Canvas.ApplyToolAt(70, 70, beginStroke: true), editor.Status);
        Assert.False(editor.Canvas.ApplyToolAt(200, 200, beginStroke: false));
        Assert.True(!editor.Objects.HasSelection);

        editor.ActiveTool = MapToolKind.Select;
        editor.Canvas.ApplyToolAt(70, 70, beginStroke: true);
        Assert.True(editor.Objects.HasSelection);
        editor.Objects.RemoveSelectedCommand.Execute(null);
        Assert.False(editor.Objects.HasSelection);
    }

    [Fact]
    public async Task A_shrine_on_a_copied_map_is_refused_and_a_called_event_is_kept_when_removed()
    {
        var content = EditorProjects.Open(_game).Snapshot;
        var copiedMap = content.Maps.Items[0].Definition with { Copy = new MapCopyRule { Kind = MapCopies.Party } };

        var (shrineEdits, shrineProblem) = ReadyObjects.Place(
            content,
            copiedMap,
            new TilePosition(2, 2),
            new ReadyObject(ReadyObjectKind.RespawnShrine)
        );
        Assert.Empty(shrineEdits);
        Assert.NotNull(shrineProblem);

        // Place a sign, have another event call it, then remove the sign from the map: its definition must remain.
        var signTile = new TilePosition(2, 2);
        await Save(snapshot =>
            ReadyObjects
                .Place(snapshot, snapshot.Maps.Items[0].Definition, signTile, new ReadyObject(ReadyObjectKind.Sign))
                .Edits
        );

        var placedSign = Assert.Single(EditorProjects.Open(_game).Snapshot.Maps.Items[0].Definition.Events, placed =>
            ReadyObjects.Covers(placed, signTile)
        );
        await Save(_ =>
            [
                new AddDefinitionEdit<EventDefinition>(
                    new EventDefinition
                    {
                        Id = new Core.Ids.ContentId<EventDefinition>(Guid.NewGuid()),
                        Name = new("event.caller.name"),
                        Pages = [new EventPage { Commands = [new CallCommand(placedSign.Event)] }],
                    }
                ),
                new SetLocalizationEdit("en", new("event.caller.name"), "Caller"),
            ]
        );

        var eventsBeforeRemove = Events();
        await Save(snapshot => ReadyObjects.Remove(snapshot, snapshot.Maps.Items[0].Definition, signTile));
        Assert.Equal(eventsBeforeRemove, Events());
    }

    [Fact]
    public void Changing_tools_cancels_picking_an_object_destination()
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        using var editor = new MapEditorViewModel();
        editor.AttachSession(session);
        _ = editor.Canvas.BuildFrame(640, 480);

        editor.ActiveTool = MapToolKind.Object;
        editor.Objects.KindIndex = (int)ReadyObjectKind.Teleporter;
        var beforeX = editor.Objects.TargetX;
        var beforeY = editor.Objects.TargetY;

        editor.Targets.PickObjectTargetCommand.Execute(null);
        editor.ActiveTool = MapToolKind.Select;
        editor.Canvas.ApplyToolAt(160, 160, beginStroke: true);

        Assert.Equal(MapToolKind.Select, editor.ActiveTool);
        Assert.Equal(beforeX, editor.Objects.TargetX);
        Assert.Equal(beforeY, editor.Objects.TargetY);
    }

    [Fact]
    public void A_hidden_passage_on_a_blocked_tile_is_refused()
    {
        var content = EditorProjects.Open(_game).Snapshot;
        var mapContent = content.Maps.Items[0];
        var blockedTile = Enumerable
            .Range(0, 100)
            .Select(index => new TilePosition(index % 10, index / 10))
            .First(tile =>
            {
                var local = TileGeometry.LocalIndex(tile);
                return mapContent.TryGetChunk(TileGeometry.ChunkOf(tile), out var chunk)
                    && chunk.Collision.IsBlocked(TileGeometry.LocalX(local), TileGeometry.LocalY(local));
            });

        var (edits, problem) = ReadyObjects.Place(
            content,
            mapContent.Definition,
            blockedTile,
            new ReadyObject(ReadyObjectKind.HiddenPassage)
        );

        Assert.Empty(edits);
        Assert.NotNull(problem);
    }

    private int Events() => EditorProjects.Open(_game).Snapshot.Definitions.Events.Items.Count;

    private int Placed() => EditorProjects.Open(_game).Snapshot.Maps.Items[0].Definition.Events.Length;

    private int Problems() => ContentValidator.Validate(EditorProjects.Open(_game).Snapshot).Diagnostics.Count;

    private int LocalizationEntryCount() =>
        EditorProjects.Open(_game).Snapshot.Localization.Locales.Values.Sum(static locale => locale.Entries.Count);

    private async Task Save(Func<ContentSnapshot, IReadOnlyList<WorkspaceEdit>> edits)
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        session.ApplyAll([.. edits(folder.Snapshot)], false);
        var saved = await session.SaveAsync(TestContext.Current.CancellationToken);
        Assert.True(
            saved.Outcome == SaveOutcome.Saved,
            string.Join(
                "; ",
                ContentValidator
                    .Validate(session.TryGetDraftSnapshot(out var draft) ? draft : folder.Snapshot)
                    .Diagnostics.Select(static d => d.Message)
            )
        );
    }
}
