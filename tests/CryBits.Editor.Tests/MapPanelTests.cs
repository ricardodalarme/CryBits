using CryBits.Content.Pipeline.Session;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Editor.Panels.Maps;
using CryBits.Editor.Services;
using Xunit;

namespace CryBits.Editor.Tests;

/// <summary>The side panels of the Maps module: map rules, areas, warp picking and spot actions.</summary>
public sealed class MapPanelTests
{
    [Fact]
    public void MapRules_AreStagedFromTheInspector()
    {
        using var session = Session();
        using var module = Module(session);

        module.Rules.FightRuleIndex = 2;
        module.Rules.CopyIndex = 1;
        module.Rules.CopyResetText = "90";
        module.Rules.DeathPercentText = "25";
        module.Rules.ReturnMapIndex = 2;
        module.Rules.ReturnX = "3";
        module.Rules.ReturnY = "4";

        var definition = Map(session).Definition;
        Assert.Equal(MapFightRule.Free, definition.FightRule);
        Assert.Equal((MapCopies.Party, (int?)90), (definition.Copy.Kind, definition.Copy.ResetSeconds));
        Assert.True(module.Rules.HasCopies);
        Assert.Equal(25, definition.Death.ExperiencePercent);
        Assert.Equal(MapTestData.SecondMapId, definition.Death.Respawn!.Value.Map);
        Assert.Equal(new TilePosition(3, 4), definition.Death.Respawn!.Value.Position);
        Assert.Contains("darkness 0", module.Rules.EnvironmentSummary, StringComparison.Ordinal);

        module.Rules.DeathPercentText = "101";
        Assert.StartsWith("Type 0 to 100", module.Status, StringComparison.Ordinal);
        module.Rules.CopyResetText = "x";
        Assert.StartsWith("Type 0 to 86400", module.Status, StringComparison.Ordinal);
    }

    [Fact]
    public void Areas_AreAddedFromTheFieldsAndRemoved()
    {
        using var session = Session();
        using var module = Module(session);
        module.Areas.KindIndex = 0;
        module.Areas.Name = "Gate";
        module.Warp.TargetMapId = MapTestData.SecondMapId;

        module.Areas.AddCommand.Execute(null);

        var area = Assert.Single(Map(session).Definition.Areas);
        Assert.Equal((MapAreaKind.Warp, "Gate", MapTestData.SecondMapId), (area.Kind, area.Name, area.Warp!.Value.Map));

        module.Areas.Selected = module.Areas.Areas[0];
        Assert.True(module.Areas.RemoveCommand.CanExecute(null));
        module.Areas.RemoveCommand.Execute(null);

        Assert.Empty(Map(session).Definition.Areas);
    }

    [Fact]
    public void PickWarpTarget_ShowsTheTargetMapAndComesBack()
    {
        using var session = Session();
        using var module = Module(session);
        module.Warp.TargetMapId = MapTestData.SecondMapId;

        module.Targets.PickWarpTargetCommand.Execute(null);
        Assert.Equal(MapTestData.SecondMapId, module.Draft.Map!.Definition.Id);

        Assert.False(module.Canvas.ApplyToolAt((32 * 3) + 1, (32 * 4) + 1, beginStroke: true));

        Assert.Equal(EditorTestData.MapId, module.Draft.Map!.Definition.Id);
        Assert.Equal((3, 4), (module.Warp.TargetX, module.Warp.TargetY));
        Assert.Equal(MapToolKind.Warp, module.ActiveTool);
    }

    [Fact]
    public void SelectedSpot_TakesAndDropsKindsAndRemovesItsWarp()
    {
        using var session = Session();
        using var module = Module(session);
        var tile = new TilePosition(1, 1);
        Assert.True(module.Placements.PlaceNpc(tile, MapTestData.Npc()));
        module.Inspector.SelectTile(tile);

        module.Npcs.SelectedIndex = 0;
        module.Spot.AddSpawnKindCommand.Execute(null);
        module.Spot.ClearSpawnKindsCommand.Execute(null);
        Assert.Empty(module.Inspector.Selection!.Npc!.Others);

        var from = new TilePosition(2, 2);
        Assert.True(module.Placements.AddWarp(from, new WarpTarget(MapTestData.SecondMapId, new TilePosition(1, 1), Direction.Down)));
        module.Inspector.SelectTile(from);
        module.Spot.RemoveSelectedWarpCommand.Execute(null);
        Assert.False(module.Spot.HasWarpSelection);
    }

    private static ProjectSession Session() => new(MapTestData.TwoMapBase(), new FakeContentStore());

    private static MapEditorViewModel Module(ProjectSession session)
    {
        var module = new MapEditorViewModel();
        module.AttachSession(session);
        return module;
    }

    private static MapContent Map(ProjectSession session)
    {
        Assert.True(session.TryGetDraftSnapshot(out var snapshot));
        return snapshot.Maps.Get(EditorTestData.MapId);
    }
}
