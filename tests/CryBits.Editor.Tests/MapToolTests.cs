using System.Collections.Immutable;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Maps;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Maps.Tiles;
using CryBits.Content.Pipeline.Maps;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Validation;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Panels.Shell;

namespace CryBits.Editor.Tests;

/// <summary>
/// The map tools route typed edits through the workspace session and keep the inspector in sync.
/// </summary>
public sealed class MapToolTests
{
    [Fact]
    public void A_stamp_repeated_by_the_brush_size_is_one_undo_step()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var size = 32;
        (module.Brush.SourceX, module.Brush.SourceY) = (size, 0);
        (module.Brush.StampWidth, module.Brush.StampHeight, module.Brush.Size) = (2, 1, 2);

        Assert.True(module.Tiles.Paint(new TilePosition(1, 1), continueStroke: false));

        var ground = Chunk(session).Ground;
        var row = Enumerable.Range(1, 4).Select(x => (int)ground[TileGeometry.LocalIndex(new(x, 2))].SourceX);
        Assert.Equal([size, size * 2, size, size * 2], row);
        session.Undo();
        Assert.False(session.CanUndo);
    }

    [Fact]
    public void Painting_a_blocked_tile_blocks_the_cell_and_erasing_frees_it()
    {
        using var session = Session(out _);
        using var module = Module(session);
        Assert.True(session.TryGetDraftSnapshot(out var draft));
        var tileset = new TilesetDefinition
        {
            Id = new ContentId<TilesetDefinition>(Guid.NewGuid()),
            Name = draft.Definitions.Tilesets.Items.Count > 0 ? draft.Definitions.Tilesets.All[0].Name : default,
            Texture = module.Brush.Entry!.Asset,
            TileWidth = 32,
            TileHeight = 32,
            Tiles = [new TilesetTile(0, 0, 0, 32, 32, Blocked: true)],
        };
        session.Apply(new AddDefinitionEdit<TilesetDefinition>(tileset));
        module.AttachSession(session);
        var tile = new TilePosition(1, 1);

        Assert.True(module.Tiles.Paint(tile, continueStroke: false));
        Assert.True(Chunk(session).Collision.IsBlocked(1, 1));

        Assert.True(module.Tiles.Erase(tile, continueStroke: false));
        Assert.False(Chunk(session).Collision.IsBlocked(1, 1));
        session.Undo();
        Assert.True(Chunk(session).Collision.IsBlocked(1, 1));
    }

    [Fact]
    public void Paint_KeepsATileSourcePast255()
    {
        using var session = Session(out _);
        using var module = Module(session);
        module.Brush.SourceX = 256;
        module.Brush.SourceY = 1024;
        var tile = new TilePosition(1, 1);

        Assert.True(module.Tiles.Paint(tile, continueStroke: false));

        module.Inspector.SelectTile(tile);
        var painted = module.Inspector.Selection!.Ground!.Value;
        Assert.Equal((256, 1024), (painted.SourceX, painted.SourceY));
    }

    [Fact]
    public void SelectedNpc_TakesARespawnDelayAndCanBeRemoved()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(1, 1);
        Assert.True(module.Placements.PlaceNpc(tile, MapTestData.Npc()));
        module.Inspector.SelectTile(tile);
        Assert.True(module.Spot.HasNpcSelection);

        module.Spot.SelectedRespawn = "45";
        module.Spot.ApplyRespawnCommand.Execute(null);

        Assert.Equal(45, module.Inspector.Selection!.Npc!.RespawnSeconds);

        module.Spot.SelectedRadius = "3";
        module.Spot.SelectedCount = "4";
        module.Spot.SelectedNightCount = "6";
        module.Spot.ApplyRespawnCommand.Execute(null);

        var area = module.Inspector.Selection!.Npc!;
        Assert.Equal((3, 4, 6, 45), (area.Radius, area.Count, area.NightCount, area.RespawnSeconds));
        module.Spot.RemoveSelectedNpcCommand.Execute(null);
        Assert.False(module.Spot.HasNpcSelection);
    }

    [Fact]
    public void Paint_Erase_UndoAndRedo_TrackTheDraft()
    {
        using var session = Session(out var gateway);
        using var module = Module(session);
        var tile = new TilePosition(1, 1);

        Assert.True(module.Tiles.Paint(tile, continueStroke: false));
        var painted = Chunk(session);
        Assert.Equal((ushort)1, painted.Ground[TileGeometry.LocalIndex(tile)].AssetIndex);

        session.Undo();
        var undone = Chunk(session);
        Assert.Equal((ushort)0, undone.Ground[TileGeometry.LocalIndex(tile)].AssetIndex);
        Assert.Equal((ushort)7, undone.Ground[TileGeometry.LocalIndex(tile)].SourceX);

        session.Redo();
        Assert.Equal((ushort)1, Chunk(session).Ground[TileGeometry.LocalIndex(tile)].AssetIndex);
        _ = gateway;
    }

    [Fact]
    public void Erase_ClearsTheCellThroughTheEmptyPaletteSlot()
    {
        var gateway = new FakeContentStore();
        using var session = new ProjectSession(MapTestData.EraseBase(), gateway);
        using var module = Module(session);
        var tile = new TilePosition(2, 2);

        Assert.Equal(0, MapEditing.FindEmptyPaletteIndex(Map(session).Definition));
        Assert.True(module.Tiles.Paint(tile, continueStroke: false));
        Assert.Equal((ushort)2, Chunk(session).Ground[TileGeometry.LocalIndex(tile)].AssetIndex);

        Assert.True(module.Tiles.Erase(tile, continueStroke: false));
        var erased = Chunk(session).Ground[TileGeometry.LocalIndex(tile)];
        Assert.Equal(MapEditing.EmptyTile, erased);
        Assert.Equal(0, erased.AssetIndex);
        Assert.True(Map(session).Definition.AssetPalette[erased.AssetIndex].IsEmpty);
    }

    [Fact]
    public void Erase_WithoutAnEmptySlot_WritesTheFirstCell()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(2, 2);

        Assert.Null(MapEditing.FindEmptyPaletteIndex(Map(session).Definition));
        Assert.True(module.Tiles.Paint(tile, continueStroke: false));

        Assert.True(module.Tiles.Erase(tile, continueStroke: false));

        var ground = Chunk(session).Ground;
        Assert.True(ground.IsEmpty || ground[TileGeometry.LocalIndex(tile)] == MapEditing.EmptyTile);
    }

    [Fact]
    public void CollisionAndAttribute_StageRealChunkEdits()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(4, 4);

        Assert.True(module.Tiles.SetCollision(tile, blocked: true));
        var blocked = Chunk(session);
        Assert.True(blocked.Collision.IsBlocked(4, 4));

        Assert.True(module.Tiles.SetAttribute(tile, new TileAttribute { Blocked = true, Light = 7 }));
        var attributed = Chunk(session);
        Assert.True(attributed.TryGetAttribute(TileGeometry.LocalIndex(tile), out var attribute));
        Assert.Equal(7, attribute!.Light);
    }

    [Fact]
    public void PaintStroke_KeepsEveryTileAndUndoesAsOneGroup()
    {
        using var session = Session(out var gateway);
        using var module = Module(session);

        Assert.True(module.Tiles.Paint(new TilePosition(0, 0), continueStroke: false));
        Assert.True(module.Tiles.Paint(new TilePosition(1, 0), continueStroke: true));
        Assert.True(module.Tiles.Paint(new TilePosition(2, 0), continueStroke: true));

        var chunk = Chunk(session);
        Assert.Equal((ushort)1, chunk.Ground[0].AssetIndex);
        Assert.Equal((ushort)1, chunk.Ground[1].AssetIndex);
        Assert.Equal((ushort)1, chunk.Ground[2].AssetIndex);

        session.Undo();
        var undone = Chunk(session);
        Assert.Equal((ushort)0, undone.Ground[0].AssetIndex);
        Assert.Equal((ushort)7, undone.Ground[0].SourceX);

        session.Redo();
        Assert.Equal((ushort)1, Chunk(session).Ground[2].AssetIndex);
        _ = gateway;
    }

    [Fact]
    public async Task PaintStroke_ReplaysEveryTileInThePublishLog()
    {
        using var session = Session(out var gateway);
        using var module = Module(session);

        module.Tiles.Paint(new TilePosition(0, 0), continueStroke: false);
        module.Tiles.Paint(new TilePosition(1, 0), continueStroke: true);
        module.Tiles.Paint(new TilePosition(2, 0), continueStroke: true);

        var edits = session.Edits;
        var result = await session.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        var tiles = edits.OfType<SetTileEdit>().ToArray();
        Assert.Equal(3, tiles.Length);
        Assert.Equal([0, 1, 2], [.. tiles.Select(static edit => edit.LocalIndex).Order()]);
    }

    [Fact]
    public void Spawn_WritesTheDefinitionAndTheTileMirror()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(5, 5);

        Assert.True(module.Placements.PlaceSpawn(tile, SpawnKind.Player, Direction.Left));

        var definition = Map(session).Definition;
        var spawn = Assert.Single(definition.Spawns);
        Assert.Equal(tile, spawn.Position);
        Assert.Equal(Direction.Left, spawn.Facing);

        var chunk = Chunk(session);
        Assert.True(chunk.TryGetAttribute(TileGeometry.LocalIndex(tile), out var attribute));
        Assert.Equal(spawn, attribute!.Spawn);

        session.Undo();
        session.Undo();
        Assert.Empty(Map(session).Definition.Spawns);

        session.Redo();
        session.Redo();
        Assert.Single(Map(session).Definition.Spawns);

        Assert.True(module.Placements.RemoveSpawn(tile));
        Assert.Empty(Map(session).Definition.Spawns);
    }

    [Fact]
    public void Npc_AddMoveAndRemove_KeepThePlacementAndMirrorTogether()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var from = new TilePosition(6, 6);
        var to = new TilePosition(7, 6);

        Assert.True(module.Placements.PlaceNpc(from, MapTestData.Npc()));
        var placement = Assert.Single(Map(session).Definition.Npcs);
        Assert.Equal(from, placement.Position);
        Assert.Equal(SpawnKind.Npc, Chunk(session).GetAttribute(TileGeometry.LocalIndex(from)).Spawn!.Value.Kind);

        module.Inspector.SelectTile(from);
        module.Spot.SelectedRadius = "3";
        module.Spot.SelectedCount = "4";
        module.Spot.SelectedNightTile = "5,6";
        module.Spot.ApplyRespawnCommand.Execute(null);

        Assert.True(module.Placements.MoveNpc(from, to));
        var moved = Assert.Single(Map(session).Definition.Npcs);
        Assert.Equal(to, moved.Position);
        Assert.Equal((3, 4), (moved.Radius, moved.Count));
        Assert.Equal(new TilePosition(5, 6), moved.NightPosition);
        Assert.False(Chunk(session).TryGetAttribute(TileGeometry.LocalIndex(from), out _));
        Assert.Equal(SpawnKind.Npc, Chunk(session).GetAttribute(TileGeometry.LocalIndex(to)).Spawn!.Value.Kind);

        Assert.True(module.Placements.RemoveNpc(to));
        Assert.Empty(Map(session).Definition.Npcs);
        Assert.False(Chunk(session).TryGetAttribute(TileGeometry.LocalIndex(to), out _));
    }

    [Fact]
    public void Warp_AddsTheEdgeAndMirrorAndRemovesBoth()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var from = new TilePosition(8, 8);
        var target = new WarpTarget(EditorTestData.MapId, new TilePosition(9, 9), Direction.Down);

        Assert.True(module.Placements.AddWarp(from, target));
        var warp = Assert.Single(Map(session).Definition.Warps);
        Assert.Equal(target, warp.Target);
        Assert.Equal(target, Chunk(session).GetAttribute(TileGeometry.LocalIndex(from)).Warp!.Value);

        Assert.True(module.Placements.RemoveWarp(from));
        Assert.Empty(Map(session).Definition.Warps);
        Assert.False(Chunk(session).TryGetAttribute(TileGeometry.LocalIndex(from), out _));
    }

    [Fact]
    public void Spawn_IsRefusedOnAnNpcTileAndLeavesTheDraftUnchanged()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(6, 6);

        Assert.True(module.Placements.PlaceNpc(tile, MapTestData.Npc()));
        var before = Chunk(session).GetAttribute(TileGeometry.LocalIndex(tile));
        var changes = session.Diff().Changes.Length;

        Assert.False(module.Placements.PlaceSpawn(tile, SpawnKind.Player, Direction.Down));

        Assert.Contains("NPC", module.Status, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(Map(session).Definition.Spawns);
        Assert.Single(Map(session).Definition.Npcs);
        Assert.Equal(before, Chunk(session).GetAttribute(TileGeometry.LocalIndex(tile)));
        Assert.Equal(changes, session.Diff().Changes.Length);
    }

    [Fact]
    public void AttributeEditor_WritesBlockedLightAndTrigger()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(3, 3);

        module.Inspector.SelectTile(tile);
        module.Attribute.Blocked = true;
        module.Attribute.Light = 5;
        module.Attribute.Trigger = "trap";

        Assert.True(module.Attribute.Apply());

        var attribute = Chunk(session).GetAttribute(TileGeometry.LocalIndex(tile));
        Assert.True(attribute.Blocked);
        Assert.Equal(5, attribute.Light);
        Assert.Equal("trap", attribute.Trigger);
        Assert.Contains(new MapCellRow("Light", "5"), module.Inspector.Rows);
        Assert.Contains("trap", module.Attribute.Summary, StringComparison.Ordinal);

        module.Attribute.Blocked = false;
        module.Attribute.Light = 2;
        module.Attribute.Trigger = string.Empty;
        module.ActiveTool = MapToolKind.Attribute;

        Assert.True(module.Canvas.ApplyToolAt(32 * 4 + 1, 32 * 4 + 1, beginStroke: true));
        var toolAttribute = Chunk(session).GetAttribute(TileGeometry.LocalIndex(new TilePosition(4, 4)));
        Assert.False(toolAttribute.Blocked);
        Assert.Equal(2, toolAttribute.Light);
        Assert.Null(toolAttribute.Trigger);
    }

    [Fact]
    public void Paint_WritesTheSelectedSourceCellAndFlags()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(5, 4);

        module.Brush.SelectedIndex = 1;
        module.Brush.SourceX = 64;
        module.Brush.SourceY = 32;
        module.Brush.Flags = TileFlags.FlipX;

        Assert.True(module.Tiles.Paint(tile, continueStroke: false));

        var painted = Chunk(session).Ground[TileGeometry.LocalIndex(tile)];
        Assert.Equal((ushort)1, painted.AssetIndex);
        Assert.Equal((ushort)64, painted.SourceX);
        Assert.Equal((ushort)32, painted.SourceY);
        Assert.Equal(TileFlags.FlipX, painted.Flags);
        Assert.Equal(64, module.Brush.Entry!.SourceX);
        Assert.Equal(32, module.Brush.Entry.SourceY);
        Assert.Equal(TileFlags.FlipX, module.Brush.Entry.Flags);
    }

    [Fact]
    public void SpawnAndWarpTools_StageTheInspectorValues()
    {
        var gateway = new FakeContentStore();
        using var session = new ProjectSession(MapTestData.TwoMapBase(), gateway);
        using var module = new MapEditorViewModel();
        module.AttachSession(session);

        module.Spawn.Kind = SpawnKind.Event;
        module.Spawn.Facing = Direction.Left;
        module.ActiveTool = MapToolKind.Spawn;

        Assert.True(module.Canvas.ApplyToolAt(32 + 1, 32 + 1, beginStroke: true));

        var spawn = Assert.Single(Map(session).Definition.Spawns);
        Assert.Equal(new TilePosition(1, 1), spawn.Position);
        Assert.Equal(SpawnKind.Event, spawn.Kind);
        Assert.Equal(Direction.Left, spawn.Facing);
        Assert.Contains("Event", module.Spawn.Summary, StringComparison.Ordinal);

        module.ActiveTool = MapToolKind.Warp;
        module.Warp.TargetMapId = MapTestData.SecondMapId;
        module.Warp.TargetX = 3;
        module.Warp.TargetY = 4;
        module.Warp.Facing = Direction.Right;

        Assert.True(module.Canvas.ApplyToolAt(32 * 2 + 1, 32 * 2 + 1, beginStroke: true));

        var warp = Assert.Single(Map(session).Definition.Warps);
        Assert.Equal(new TilePosition(2, 2), warp.From);
        Assert.Equal(MapTestData.SecondMapId, warp.Target.Map);
        Assert.Equal(new TilePosition(3, 4), warp.Target.Position);
        Assert.Equal(Direction.Right, warp.Target.Facing);
        Assert.Contains("warp target", module.Warp.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void WarpTool_DefaultsToAnotherMapInsteadOfItsOwnOrigin()
    {
        var gateway = new FakeContentStore();
        using var session = new ProjectSession(MapTestData.TwoMapBase(), gateway);
        using var module = new MapEditorViewModel();
        module.AttachSession(session);
        module.ActiveTool = MapToolKind.Warp;

        Assert.True(module.Canvas.ApplyToolAt(32 * 5 + 1, 32 * 5 + 1, beginStroke: true));

        var warp = Assert.Single(Map(session).Definition.Warps);
        Assert.Equal(MapTestData.SecondMapId, warp.Target.Map);
        Assert.Equal(new TilePosition(0, 0), warp.Target.Position);
        Assert.NotEqual(warp.From, warp.Target.Position);
    }

    [Fact]
    public void ApplySequence_RollsBackAStepRejectedAfterAValidOne()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var valid = MapEditing.Paint(
            EditorTestData.MapId,
            new TilePosition(1, 1),
            MapTileLayer.Ground,
            new MapTile(1, 0, 0, TileFlags.None)
        );
        var invalid = MapEditing.Paint(
            MapId.Empty,
            new TilePosition(2, 2),
            MapTileLayer.Ground,
            new MapTile(1, 0, 0, TileFlags.None)
        );

        Assert.False(module.Draft.ApplySequence([valid, invalid]));

        Assert.Empty(session.Diff().Changes);
        Assert.Equal((ushort)7, Chunk(session).Ground[TileGeometry.LocalIndex(new TilePosition(1, 1))].SourceX);
    }

    [Fact]
    public void SpawnAndWarpMirrors_PreserveTheExistingAttributePayload()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var spawnTile = new TilePosition(9, 3);
        var warpTile = new TilePosition(9, 4);

        Assert.True(
            module.Tiles.SetAttribute(
                spawnTile,
                new TileAttribute
                {
                    Blocked = true,
                    Light = 3,
                    Trigger = "spawn-trigger",
                }
            )
        );
        Assert.True(module.Placements.PlaceSpawn(spawnTile, SpawnKind.Player, Direction.Down));

        var spawnAttribute = Chunk(session).GetAttribute(TileGeometry.LocalIndex(spawnTile));
        Assert.NotNull(spawnAttribute.Spawn);
        Assert.True(spawnAttribute.Blocked);
        Assert.Equal(3, spawnAttribute.Light);
        Assert.Equal("spawn-trigger", spawnAttribute.Trigger);

        var target = new WarpTarget(EditorTestData.MapId, new TilePosition(1, 2), Direction.Up);
        Assert.True(
            module.Tiles.SetAttribute(
                warpTile,
                new TileAttribute
                {
                    Blocked = true,
                    Light = 4,
                    Trigger = "warp-trigger",
                }
            )
        );
        Assert.True(module.Placements.AddWarp(warpTile, target));

        var warpAttribute = Chunk(session).GetAttribute(TileGeometry.LocalIndex(warpTile));
        Assert.Equal(target, warpAttribute.Warp!.Value);
        Assert.True(warpAttribute.Blocked);
        Assert.Equal(4, warpAttribute.Light);
        Assert.Equal("warp-trigger", warpAttribute.Trigger);
    }

    [Fact]
    public void Inspector_ReflectsTheSelectedTileAndActivePaletteEntry()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(3, 2);

        module.Brush.SelectedIndex = 1;
        Assert.StartsWith("1:", module.Brush.Summary, StringComparison.Ordinal);
        Assert.True(module.Tiles.Paint(tile, continueStroke: false));

        module.Inspector.SelectTile(tile);
        Assert.True(module.Inspector.HasSelection);
        Assert.Equal(tile, module.Inspector.SelectedTile);
        Assert.NotNull(module.Inspector.Selection);
        Assert.Equal(1, module.Inspector.Selection!.ActivePaletteIndex);
        Assert.Contains(module.Inspector.Rows, static row => row.Label == "Ground" && row.Value != "None");

        Assert.True(module.Tiles.SetCollision(tile, blocked: true));
        Assert.Contains(new MapCellRow("Blocked", "Yes"), module.Inspector.Rows);

        Assert.True(module.Placements.PlaceSpawn(tile, SpawnKind.Player, Direction.Down));
        Assert.Contains(module.Inspector.Rows, static row => row.Label == "Spawn");

        var npcTile = new TilePosition(4, 2);
        Assert.True(module.Placements.PlaceNpc(npcTile, MapTestData.Npc()));
        module.Inspector.SelectTile(npcTile);
        Assert.Contains(module.Inspector.Rows, static row => row.Label == "NPC");
    }

    [Fact]
    public async Task Shell_MergesMapEditorDiagnosticsIntoTheDiagnosticsPanel()
    {
        var gateway = new FakeContentStore { BaseSnapshot = MapTestData.ValidationBase() };
        using var shell = new ShellViewModel(new FakeEditorDialogs(), EditorTestData.Options());

        await shell.ShowAsync(
            new ProjectSession(gateway.BaseSnapshot, gateway),
            "test",
            TestContext.Current.CancellationToken
        );

        Assert.Contains(shell.Checking.Diagnostics, diagnostic =>
            diagnostic.Code == MapValidationScanner.DuplicatePaletteAsset
        );
    }

    [Fact]
    public void PaletteValidation_ReportsEditorOnlyPaletteAndSourceIssues()
    {
        var palette = ImmutableArray.Create(AssetId.Empty, EditorTestData.TextureId, EditorTestData.TextureId);
        var chunk = MapTestData.ChunkWithTiles(new MapTestData.TileValue(0, 1), new MapTestData.TileValue(1, 250));
        var definition = MapTestData.Definition(palette) with
        {
            Chunks = new ChunkIndex([new ChunkEntry(MapTestData.FirstChunk, chunk.Hash)]),
        };
        var map = new MapContent(
            definition,
            ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(MapTestData.FirstChunk, chunk)
        );

        var diagnostics = MapValidationScanner.Scan(map, MapTestData.Assets());

        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == MapValidationScanner.DuplicatePaletteAsset);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == MapValidationScanner.EmptyPaletteTile);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == MapValidationScanner.TileSourceOutOfBounds);
        Assert.Equal(3, diagnostics.Length);
        Assert.Contains(diagnostics, diagnostic =>
            diagnostic.Code == MapValidationScanner.DuplicatePaletteAsset
            && string.Equals(
                diagnostic.Source,
                FormattableString.Invariant($"map/{EditorTestData.MapId.Value:D}"),
                StringComparison.Ordinal
            )
        );
        Assert.All(
            diagnostics.Where(static diagnostic => diagnostic.Code != MapValidationScanner.DuplicatePaletteAsset),
            diagnostic =>
                Assert.Contains(
                    FormattableString.Invariant($"map/{EditorTestData.MapId.Value:D}/chunk/0,0"),
                    diagnostic.Source,
                    StringComparison.Ordinal
                )
        );
    }

    [Fact]
    public void Scanner_TreatsADefaultEmptySlotAtAnyIndexAsIntentional()
    {
        ImmutableArray<AssetId> palette = [EditorTestData.TextureId, AssetId.Empty];
        var intentional = MapWithPalette(palette, MapTestData.ChunkWithTiles(new MapTestData.TileValue(1, 0)));
        var accidental = MapWithPalette(palette, MapTestData.ChunkWithTiles(new MapTestData.TileValue(1, 4)));

        Assert.DoesNotContain(MapValidationScanner.Scan(intentional, MapTestData.Assets()), diagnostic =>
            diagnostic.Code == MapValidationScanner.EmptyPaletteTile
        );
        Assert.Contains(MapValidationScanner.Scan(accidental, MapTestData.Assets()), diagnostic =>
            diagnostic.Code == MapValidationScanner.EmptyPaletteTile
        );
    }

    [Fact]
    public void Scanner_DoesNotRepeatValidatorOwnedRules()
    {
        var chunk = MapTestData.FilledChunk(MapTestData.FirstChunk, assetIndex: 9, source: 0);
        var definition = MapTestData.Definition([EditorTestData.TextureId]) with
        {
            Chunks = new ChunkIndex([new ChunkEntry(MapTestData.FirstChunk, chunk.Hash)]),
            Spawns = [new SpawnPoint(0, new TilePosition(-1, -1), Direction.Down, SpawnKind.Player)],
        };
        var map = new MapContent(
            definition,
            ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(MapTestData.FirstChunk, chunk)
        );

        Assert.Empty(MapValidationScanner.Scan(map, MapTestData.Assets()));
    }

    [Fact]
    public void Diagnostics_ScanEveryDraftMapNotOnlyTheSelectedOne()
    {
        var gateway = new FakeContentStore();
        using var session = new ProjectSession(MapTestData.TwoMapBase(), gateway);
        using var module = new MapEditorViewModel();
        module.AttachSession(session);

        Assert.Equal(EditorTestData.MapId, module.Draft.Map!.Definition.Id);
        Assert.Contains(module.EditorDiagnostics, diagnostic =>
            diagnostic.Code == MapValidationScanner.DuplicatePaletteAsset
            && diagnostic.Source is { } source
            && source.Contains(
                FormattableString.Invariant($"map/{MapTestData.SecondMapId.Value:D}"),
                StringComparison.Ordinal
            )
        );
    }

    [Fact]
    public async Task Publish_RebaseRefreshesTheMapModuleAndCanvas()
    {
        using var session = Session(out var gateway);
        using var module = Module(session);
        _ = module.Canvas.BuildFrame(640, 480);
        Assert.Equal(1, module.Canvas.CachedChunkCount);
        module.Tiles.Paint(new TilePosition(1, 1), continueStroke: false);

        var invalidations = 0;
        module.Canvas.FrameInvalidated += (_, _) => invalidations++;
        var before = module.Draft.Revision;

        var result = await session.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.NotEqual(before, module.Draft.Revision);
        Assert.Equal(session.DraftRevision, module.Draft.Revision);
        Assert.Equal(1, invalidations);
        Assert.Equal(0, module.Canvas.CachedChunkCount);
    }

    [Fact]
    public void DefinitionChangeAndMapSwitch_InvalidateTheCanvasCache()
    {
        var gateway = new FakeContentStore();
        using var session = new ProjectSession(MapTestData.TwoMapBase(), gateway);
        using var module = new MapEditorViewModel();
        module.AttachSession(session);

        _ = module.Canvas.BuildFrame(640, 480);
        Assert.Equal(1, module.Canvas.CachedChunkCount);

        Assert.True(module.Placements.PlaceSpawn(new TilePosition(1, 1), SpawnKind.Player, Direction.Down));
        Assert.Equal(0, module.Canvas.CachedChunkCount);

        module.Draft.SelectMap(MapTestData.SecondMapId);
        _ = module.Canvas.BuildFrame(640, 480);
        Assert.Equal(1, module.Canvas.CachedChunkCount);
        module.Draft.SelectMap(EditorTestData.MapId);
        Assert.Equal(0, module.Canvas.CachedChunkCount);
    }

    [Fact]
    public void ApplyToolAt_DispatchesScreenPixelsToTheTile()
    {
        using var session = Session(out _);
        using var module = Module(session);
        module.ActiveTool = MapToolKind.Paint;

        Assert.True(module.Canvas.ApplyToolAt(32 * 2 + 17, 32 * 3 + 9, beginStroke: true));

        Assert.Equal(new TilePosition(2, 3), module.Inspector.SelectedTile);
        Assert.Equal((ushort)1, Chunk(session).Ground[TileGeometry.LocalIndex(new TilePosition(2, 3))].AssetIndex);
    }

    [Fact]
    public void Rectangular_areas_are_added_and_removed_without_snapping_to_tiles()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var area = new MapArea(1, MapAreaKind.Event, new WorldRect(32, 64, 96, 48), name: "gate", trigger: "open");

        Assert.True(module.Areas.Add(area));
        var saved = Assert.Single(Map(session).Definition.Areas);
        Assert.Equal(area.Rect, saved.Rect);
        Assert.Equal("gate", module.Areas.Areas[0].Name);
        Assert.True(module.Areas.Remove(1));
        Assert.Empty(Map(session).Definition.Areas);
    }

    [Fact]
    public void SnapToGrid_IsOnByDefault_AndOffPlacesNpcAtTheExactWorldPosition()
    {
        using var session = Session(out _);
        using var module = Module(session);
        Assert.True(module.SnapToGrid);
        var tile = new TilePosition(2, 3);
        var world = new WorldPosition((2 * WorldUnits.PerTile) + (17 * 32), (3 * WorldUnits.PerTile) + (9 * 32));

        Assert.True(module.Placements.PlaceNpc(tile, MapTestData.Npc(), world));

        var placement = Assert.Single(Map(session).Definition.Npcs);
        Assert.Equal(tile, placement.Position);
        Assert.Equal(world, placement.World);
    }

    private static MapContent MapWithPalette(ImmutableArray<AssetId> palette, MapChunk chunk)
    {
        var definition = MapTestData.Definition(palette) with
        {
            Chunks = new ChunkIndex([new ChunkEntry(MapTestData.FirstChunk, chunk.Hash)]),
        };

        return new MapContent(
            definition,
            ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(MapTestData.FirstChunk, chunk)
        );
    }

    [Fact]
    public void Erase_UsesAnEmptyPaletteSlotAtAnyIndex()
    {
        var gateway = new FakeContentStore();
        using var session = new ProjectSession(MapTestData.EraseBaseWithEmptyAtOne(), gateway);
        using var module = Module(session);
        module.Brush.SelectedIndex = 2;
        var tile = new TilePosition(2, 2);

        Assert.Equal(1, MapEditing.FindEmptyPaletteIndex(Map(session).Definition));
        Assert.True(module.Tiles.Paint(tile, continueStroke: false));
        Assert.Equal((ushort)2, Chunk(session).Ground[TileGeometry.LocalIndex(tile)].AssetIndex);

        Assert.True(module.Tiles.Erase(tile, continueStroke: false));

        var erased = Chunk(session).Ground[TileGeometry.LocalIndex(tile)];
        Assert.Equal(1, erased.AssetIndex);
        Assert.True(Map(session).Definition.AssetPalette[erased.AssetIndex].IsEmpty);
    }

    [Fact]
    public async Task AttributeInspector_PreservesTheSpawnMirror()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(11, 3);

        Assert.True(module.Placements.PlaceSpawn(tile, SpawnKind.Player, Direction.Down));
        module.Inspector.SelectTile(tile);
        module.Attribute.Blocked = true;

        Assert.True(module.Attribute.Apply());

        var attribute = Chunk(session).GetAttribute(TileGeometry.LocalIndex(tile));
        Assert.True(attribute.Blocked);
        var authored = Assert.Single(Map(session).Definition.Spawns);
        Assert.Equal(authored, attribute.Spawn!.Value);
        await AssertNoInvalidAttributeAsync(session);
    }

    [Fact]
    public async Task AttributeTool_PreservesTheSpawnMirror()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(11, 4);

        Assert.True(module.Placements.PlaceSpawn(tile, SpawnKind.Player, Direction.Down));
        module.Attribute.Blocked = true;
        module.ActiveTool = MapToolKind.Attribute;

        Assert.True(module.Canvas.ApplyToolAt((32 * tile.X) + 1, (32 * tile.Y) + 1, beginStroke: true));

        var attribute = Chunk(session).GetAttribute(TileGeometry.LocalIndex(tile));
        Assert.True(attribute.Blocked);
        var authored = Assert.Single(Map(session).Definition.Spawns);
        Assert.Equal(authored, attribute.Spawn!.Value);
        await AssertNoInvalidAttributeAsync(session);
    }

    [Fact]
    public async Task AttributeInspector_PreservesTheWarpMirror()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(12, 3);
        var target = new WarpTarget(EditorTestData.MapId, new TilePosition(1, 2), Direction.Up);

        Assert.True(module.Placements.AddWarp(tile, target));
        module.Inspector.SelectTile(tile);
        module.Attribute.Blocked = true;

        Assert.True(module.Attribute.Apply());

        var attribute = Chunk(session).GetAttribute(TileGeometry.LocalIndex(tile));
        Assert.True(attribute.Blocked);
        Assert.Equal(target, attribute.Warp!.Value);
        await AssertNoInvalidAttributeAsync(session);
    }

    [Fact]
    public async Task AttributeTool_PreservesTheWarpMirror()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(12, 4);
        var target = new WarpTarget(EditorTestData.MapId, new TilePosition(1, 2), Direction.Up);

        Assert.True(module.Placements.AddWarp(tile, target));
        module.Attribute.Blocked = true;
        module.ActiveTool = MapToolKind.Attribute;

        Assert.True(module.Canvas.ApplyToolAt((32 * tile.X) + 1, (32 * tile.Y) + 1, beginStroke: true));

        var attribute = Chunk(session).GetAttribute(TileGeometry.LocalIndex(tile));
        Assert.True(attribute.Blocked);
        Assert.Equal(target, attribute.Warp!.Value);
        await AssertNoInvalidAttributeAsync(session);
    }

    [Fact]
    public async Task AttributeInspector_PreservesTheNpcMirror()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(13, 3);

        Assert.True(module.Placements.PlaceNpc(tile, MapTestData.Npc()));
        module.Inspector.SelectTile(tile);
        module.Attribute.Blocked = true;

        Assert.True(module.Attribute.Apply());

        var attribute = Chunk(session).GetAttribute(TileGeometry.LocalIndex(tile));
        Assert.True(attribute.Blocked);
        Assert.Equal(SpawnKind.Npc, attribute.Spawn!.Value.Kind);
        await AssertNoInvalidAttributeAsync(session);
    }

    [Fact]
    public async Task AttributeTool_PreservesTheNpcMirror()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(13, 4);

        Assert.True(module.Placements.PlaceNpc(tile, MapTestData.Npc()));
        module.Attribute.Blocked = true;
        module.ActiveTool = MapToolKind.Attribute;

        Assert.True(module.Canvas.ApplyToolAt((32 * tile.X) + 1, (32 * tile.Y) + 1, beginStroke: true));

        var attribute = Chunk(session).GetAttribute(TileGeometry.LocalIndex(tile));
        Assert.True(attribute.Blocked);
        Assert.Equal(SpawnKind.Npc, attribute.Spawn!.Value.Kind);
        await AssertNoInvalidAttributeAsync(session);
    }

    [Fact]
    public void AttributeEditor_ClearsBackToNoAttributeOnAPlainTile()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(14, 3);

        module.Inspector.SelectTile(tile);
        module.Attribute.Blocked = true;
        module.Attribute.Light = 2;
        module.Attribute.Trigger = "trap";
        Assert.True(module.Attribute.Apply());
        Assert.True(Chunk(session).TryGetAttribute(TileGeometry.LocalIndex(tile), out _));

        module.Attribute.Blocked = false;
        module.Attribute.Light = 0;
        module.Attribute.Trigger = string.Empty;
        Assert.True(module.Attribute.Apply());

        Assert.False(Chunk(session).TryGetAttribute(TileGeometry.LocalIndex(tile), out _));
    }

    private static async Task AssertNoInvalidAttributeAsync(ProjectSession session)
    {
        var result = await session.ValidateAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Code == ValidationCodes.InvalidAttribute);
    }

    private static ProjectSession Session(out FakeContentStore gateway)
    {
        gateway = new FakeContentStore();
        return new ProjectSession(MapTestData.PaintableBase(), gateway);
    }

    private static MapEditorViewModel Module(ProjectSession session)
    {
        var module = new MapEditorViewModel();
        module.AttachSession(session);
        module.Brush.SelectedIndex = 1;
        return module;
    }

    private static MapContent Map(ProjectSession session)
    {
        Assert.True(session.TryGetDraftSnapshot(out var snapshot));
        return snapshot.Maps.Get(EditorTestData.MapId);
    }

    private static MapChunk Chunk(ProjectSession session)
    {
        var map = Map(session);
        Assert.True(map.TryGetChunk(MapTestData.FirstChunk, out var chunk));
        return chunk;
    }
}
