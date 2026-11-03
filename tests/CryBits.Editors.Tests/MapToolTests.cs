using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Maps;
using CryBits.Content.Workspace.Documents;
using CryBits.Content.Workspace.Editing;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editors.Modules.Maps;
using CryBits.Editors.Services;
using CryBits.Editors.ViewModels;
using System.Collections.Immutable;
using Xunit;

namespace CryBits.Editors.Tests;

/// <summary>
/// The map tools route typed edits through the workspace session and keep the inspector in sync.
/// </summary>
public sealed class MapToolTests
{
    [Fact]
    public void Paint_Erase_UndoAndRedo_TrackTheDraft()
    {
        using var session = Session(out var gateway);
        using var module = Module(session);
        var tile = new TilePosition(1, 1);

        Assert.True(module.Paint(tile, continueStroke: false));
        MapChunk painted = Chunk(session);
        Assert.Equal((ushort)1, painted.Ground[TileGeometry.LocalIndex(tile)].AssetIndex);

        session.Undo();
        MapChunk undone = Chunk(session);
        Assert.Equal((ushort)0, undone.Ground[TileGeometry.LocalIndex(tile)].AssetIndex);
        Assert.Equal((byte)7, undone.Ground[TileGeometry.LocalIndex(tile)].SourceX);

        session.Redo();
        Assert.Equal((ushort)1, Chunk(session).Ground[TileGeometry.LocalIndex(tile)].AssetIndex);
        _ = gateway;
    }

    [Fact]
    public void Erase_ClearsTheCellBackToTheEmptyTile()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(2, 2);

        Assert.True(module.Paint(tile, continueStroke: false));
        Assert.Equal((ushort)1, Chunk(session).Ground[TileGeometry.LocalIndex(tile)].AssetIndex);

        Assert.True(module.Erase(tile, continueStroke: false));
        Assert.Equal(MapEditFactory.EmptyTile, Chunk(session).Ground[TileGeometry.LocalIndex(tile)]);
    }

    [Fact]
    public void CollisionAndAttribute_StageRealChunkEdits()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(4, 4);

        Assert.True(module.SetCollision(tile, blocked: true));
        MapChunk blocked = Chunk(session);
        Assert.True(blocked.Collision.IsBlocked(4, 4));

        Assert.True(module.SetTileAttribute(tile, new TileAttribute { Blocked = true, Light = 7 }));
        MapChunk attributed = Chunk(session);
        Assert.True(attributed.TryGetAttribute(TileGeometry.LocalIndex(tile), out TileAttribute? attribute));
        Assert.Equal(7, attribute!.Light);
    }

    [Fact]
    public void PaintStroke_KeepsEveryTileAndUndoesAsOneGroup()
    {
        using var session = Session(out var gateway);
        using var module = Module(session);

        Assert.True(module.Paint(new TilePosition(0, 0), continueStroke: false));
        Assert.True(module.Paint(new TilePosition(1, 0), continueStroke: true));
        Assert.True(module.Paint(new TilePosition(2, 0), continueStroke: true));

        MapChunk chunk = Chunk(session);
        Assert.Equal((ushort)1, chunk.Ground[0].AssetIndex);
        Assert.Equal((ushort)1, chunk.Ground[1].AssetIndex);
        Assert.Equal((ushort)1, chunk.Ground[2].AssetIndex);

        session.Undo();
        MapChunk undone = Chunk(session);
        Assert.Equal((ushort)0, undone.Ground[0].AssetIndex);
        Assert.Equal((byte)7, undone.Ground[0].SourceX);

        session.Redo();
        Assert.Equal((ushort)1, Chunk(session).Ground[2].AssetIndex);
        _ = gateway;
    }

    [Fact]
    public async Task PaintStroke_ReplaysEveryTileInThePublishLog()
    {
        using var session = Session(out var gateway);
        using var module = Module(session);

        module.Paint(new TilePosition(0, 0), continueStroke: false);
        module.Paint(new TilePosition(1, 0), continueStroke: true);
        module.Paint(new TilePosition(2, 0), continueStroke: true);

        EditorPublishResult result = await session.PublishAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EditorPublishOutcome.Published, result.Outcome);
        SetTileEdit[] tiles = gateway.LastEdits.OfType<SetTileEdit>().ToArray();
        Assert.Equal(3, tiles.Length);
        Assert.Equal([0, 1, 2], tiles.Select(static edit => edit.LocalIndex).Order().ToArray());
    }

    [Fact]
    public void Spawn_WritesTheDefinitionAndTheTileMirror()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(5, 5);

        Assert.True(module.PlaceSpawn(tile, SpawnKind.Player, Direction.Left));

        MapDefinition definition = Map(session).Definition;
        SpawnPoint spawn = Assert.Single(definition.Spawns);
        Assert.Equal(tile, spawn.Position);
        Assert.Equal(Direction.Left, spawn.Facing);

        MapChunk chunk = Chunk(session);
        Assert.True(chunk.TryGetAttribute(TileGeometry.LocalIndex(tile), out TileAttribute? attribute));
        Assert.Equal(spawn, attribute!.Spawn);

        session.Undo();
        session.Undo();
        Assert.Empty(Map(session).Definition.Spawns);

        session.Redo();
        session.Redo();
        Assert.Single(Map(session).Definition.Spawns);

        Assert.True(module.RemoveSpawn(tile));
        Assert.Empty(Map(session).Definition.Spawns);
    }

    [Fact]
    public void Npc_AddMoveAndRemove_KeepThePlacementAndMirrorTogether()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var from = new TilePosition(6, 6);
        var to = new TilePosition(7, 6);

        Assert.True(module.PlaceNpc(from, MapTestData.Npc()));
        NpcPlacement placement = Assert.Single(Map(session).Definition.Npcs);
        Assert.Equal(from, placement.Position);
        Assert.Equal(SpawnKind.Npc, Chunk(session).GetAttribute(TileGeometry.LocalIndex(from)).Spawn!.Value.Kind);

        Assert.True(module.MoveNpc(from, to));
        NpcPlacement moved = Assert.Single(Map(session).Definition.Npcs);
        Assert.Equal(to, moved.Position);
        Assert.False(Chunk(session).TryGetAttribute(TileGeometry.LocalIndex(from), out _));
        Assert.Equal(SpawnKind.Npc, Chunk(session).GetAttribute(TileGeometry.LocalIndex(to)).Spawn!.Value.Kind);

        Assert.True(module.RemoveNpc(to));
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

        Assert.True(module.AddWarp(from, target));
        WarpEdge warp = Assert.Single(Map(session).Definition.Warps);
        Assert.Equal(target, warp.Target);
        Assert.Equal(target, Chunk(session).GetAttribute(TileGeometry.LocalIndex(from)).Warp!.Value);

        Assert.True(module.RemoveWarp(from));
        Assert.Empty(Map(session).Definition.Warps);
        Assert.False(Chunk(session).TryGetAttribute(TileGeometry.LocalIndex(from), out _));
    }

    [Fact]
    public void Inspector_ReflectsTheSelectedTileAndActivePaletteEntry()
    {
        using var session = Session(out _);
        using var module = Module(session);
        var tile = new TilePosition(3, 2);

        module.SelectedPaletteIndex = 1;
        Assert.StartsWith("1:", module.PaletteSummary, StringComparison.Ordinal);
        Assert.True(module.Paint(tile, continueStroke: false));

        module.SelectTile(tile);
        Assert.True(module.HasSelection);
        Assert.Equal(tile, module.SelectedTile);
        Assert.NotNull(module.Selection);
        Assert.Equal(1, module.Selection!.ActivePaletteIndex);
        Assert.Contains("palette 1", module.GroundSummary, StringComparison.Ordinal);

        Assert.True(module.SetCollision(tile, blocked: true));
        Assert.Equal("blocked", module.CollisionSummary);

        Assert.True(module.PlaceSpawn(tile, SpawnKind.Player, Direction.Down));
        Assert.Contains("spawn 0", module.SpawnSummary, StringComparison.Ordinal);

        var npcTile = new TilePosition(4, 2);
        Assert.True(module.PlaceNpc(npcTile, MapTestData.Npc()));
        module.SelectTile(npcTile);
        Assert.Contains("npc", module.NpcSummary, StringComparison.Ordinal);

        Assert.Contains(module.InspectorLines, line => line.StartsWith("collision:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Shell_MergesMapEditorDiagnosticsIntoTheDiagnosticsPanel()
    {
        var gateway = new FakeContentServiceGateway { BaseSnapshot = MapTestData.ValidationBase() };
        using var shell = new ShellViewModel(
            new FakeEditorSessionFactory(gateway),
            new FakeEditorDialogs(),
            EditorTestData.Options());

        await shell.OpenAsync(EditorTestData.BaseRevision, TestContext.Current.CancellationToken);

        Assert.Contains(
            shell.Diagnostics,
            diagnostic => diagnostic.Code == MapValidationScanner.DuplicatePaletteAsset);
    }

    [Fact]
    public void PaletteValidation_ReportsEditorOnlyPaletteAndSourceIssues()
    {
        var palette = ImmutableArray.Create(AssetId.Empty, EditorTestData.TextureId, EditorTestData.TextureId);
        var chunk = MapTestData.ChunkWithTiles(
            new MapTestData.TileValue(0, 1),
            new MapTestData.TileValue(1, 250));
        MapDefinition definition = MapTestData.Definition(palette) with
        {
            Chunks = new ChunkIndex([new ChunkEntry(MapTestData.FirstChunk, chunk.Hash)]),
        };
        var map = new MapContent(
            definition,
            ImmutableDictionary<ChunkCoord, MapChunk>.Empty.Add(MapTestData.FirstChunk, chunk));

        ImmutableArray<Diagnostic> diagnostics = MapValidationScanner.Scan(map, MapTestData.Assets());

        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == MapValidationScanner.DuplicatePaletteAsset);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == MapValidationScanner.EmptyPaletteTile);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == MapValidationScanner.TileSourceOutOfBounds);
        Assert.Equal(3, diagnostics.Length);
        Assert.Contains(
            diagnostics,
            diagnostic => diagnostic.Code == MapValidationScanner.DuplicatePaletteAsset &&
                string.Equals(
                    diagnostic.Source,
                    FormattableString.Invariant($"map/{EditorTestData.MapId.Value:D}"),
                    StringComparison.Ordinal));
        Assert.All(
            diagnostics.Where(static diagnostic =>
                diagnostic.Code != MapValidationScanner.DuplicatePaletteAsset),
            diagnostic => Assert.Contains(
                FormattableString.Invariant($"map/{EditorTestData.MapId.Value:D}/chunk/0,0"),
                diagnostic.Source,
                StringComparison.Ordinal));
    }

    private static EditorWorkspaceSession Session(out FakeContentServiceGateway gateway)
    {
        gateway = new FakeContentServiceGateway();
        return new EditorWorkspaceSession(MapTestData.PaintableBase(), gateway, "test-editor");
    }

    private static MapEditorViewModel Module(EditorWorkspaceSession session)
    {
        var module = new MapEditorViewModel();
        module.AttachSession(session);
        module.SelectedPaletteIndex = 1;
        return module;
    }

    private static MapContent Map(EditorWorkspaceSession session)
    {
        Assert.True(session.TryGetDraftSnapshot(out var snapshot));
        return snapshot.Maps.Get(EditorTestData.MapId);
    }

    private static MapChunk Chunk(EditorWorkspaceSession session)
    {
        MapContent map = Map(session);
        Assert.True(map.TryGetChunk(MapTestData.FirstChunk, out MapChunk? chunk));
        return chunk!;
    }
}
