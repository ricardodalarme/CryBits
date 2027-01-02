using System.Text.Json;
using CryBits.Client.Inventory;
using CryBits.Client.Maps;
using CryBits.Client.Replication;
using CryBits.Client.Session;
using CryBits.Client.Settings;
using CryBits.Client.Startup;
using CryBits.Client.Tests.Replication;
using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Client.Tests.Screens.Minimap;

/// <summary>Headless tests for the corner minimap: zoom, round/square shape, per-map visibility and HUD layout.</summary>
public sealed class MinimapWindowTests
{
    private static readonly EntityKey Local = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));
    private static readonly MapId EnabledMapId = new(Guid.Parse("77777777-0000-4000-8000-000000000001"));
    private static readonly MapId DisabledMapId = new(Guid.Parse("77777777-0000-4000-8000-000000000002"));

    [Fact]
    public void Zoom_and_shape_controls_clamp_and_persist_to_client_options()
    {
        var directory = Directory.CreateTempSubdirectory("crybits-minimap-");
        try
        {
            var store = new ClientOptionsStore(Path.Combine(directory.FullName, "user-options.txt"));
            var content = SnapshotWithMaps();
            var world = new ReplicaWorld();
            var screens = CreateScreens(world, store, () => content);
            var minimap = screens.Get<MinimapWindow>();

            Assert.Equal(ClientOptions.DefaultMinimapZoom, minimap.Zoom);
            Assert.False(minimap.IsRound);
            Assert.Equal("Square", screens.Bindings.Values["minimap.shape"]());

            screens.Bindings.Actions["rpg.minimap_zoom_in"]();
            screens.Bindings.Actions["rpg.minimap_zoom_in"]();
            screens.Bindings.Actions["rpg.minimap_zoom_in"]();
            Assert.Equal(ClientOptions.MaximumMinimapZoom, minimap.Zoom);

            screens.Bindings.Actions["rpg.minimap_shape"]();
            Assert.True(minimap.IsRound);
            Assert.Equal("Round", screens.Bindings.Values["minimap.shape"]());

            var reloaded = store.Load();
            Assert.Equal(ClientOptions.MaximumMinimapZoom, reloaded.MinimapZoom);
            Assert.True(reloaded.MinimapRound);
            Assert.Equal("Minimap zoom: 4", screens.Bindings.Values["settings.minimap_zoom"]());
            Assert.Equal("Minimap: round", screens.Bindings.Values["settings.minimap_shape"]());

            for (var i = 0; i < 6; i++)
            {
                screens.Bindings.Actions["rpg.minimap_zoom_out"]();
            }

            Assert.Equal(ClientOptions.MinimumMinimapZoom, minimap.Zoom);
            Assert.Equal(ClientOptions.MinimumMinimapZoom, store.Load().MinimapZoom);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Minimap_hides_when_map_disables_it_or_a_modal_window_is_open()
    {
        var content = SnapshotWithMaps();
        var world = new ReplicaWorld();
        var synchronizer = new ReplicaSynchronizer(world, ZoneId.Empty);
        var runtime = new ClientRuntime(synchronizer);
        var screens = new ScreenList(
            HostTestKit.Session(HostTestKit.OnlineOptions()),
            runtime,
            world,
            new ClientUiLocalPlayer { Key = Local, Name = "Hero" },
            () => content
        );

        // Before the player enters a map, the minimap stays hidden.
        Assert.False(screens.Bindings.Flags["minimap.visible"]());

        synchronizer.Apply(
            SnapshotFactory.Decode(
                SnapshotFactory.Encode(
                    snapshotSequence: 1,
                    keyframe: true,
                    serverTick: 1,
                    spawns: [SnapshotFactory.PlayerSpawn(1, Local, 5, 5)],
                    zone: SnapshotFactory.Zone,
                    map: EnabledMapId
                )
            )
        );
        screens.Update();
        Assert.True(screens.Bindings.Flags["minimap.visible"]());

        // Opening an item/modal window hides the corner minimap so panels never overlap.
        screens.Get<InventoryWindow>().IsOpen = true;
        screens.Update();
        Assert.False(screens.Bindings.Flags["minimap.visible"]());

        screens.Get<InventoryWindow>().IsOpen = false;
        screens.Update();
        Assert.True(screens.Bindings.Flags["minimap.visible"]());

        // Warping onto a map where the game maker turned the minimap off hides it completely.
        synchronizer.Apply(
            SnapshotFactory.Decode(
                SnapshotFactory.Encode(
                    snapshotSequence: 2,
                    keyframe: true,
                    serverTick: 2,
                    spawns: [SnapshotFactory.PlayerSpawn(1, Local, 3, 3)],
                    zone: SnapshotFactory.Zone,
                    map: DisabledMapId
                )
            )
        );
        screens.Update();
        Assert.False(screens.Bindings.Flags["minimap.visible"]());
    }

    [Theory]
    [InlineData(960, 540)]
    [InlineData(1280, 720)]
    public void Minimap_fits_hud_corner_without_overlapping_fixed_hud_or_its_own_buttons(int width, int height)
    {
        using var file = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(StarterGameContentTests.SampleRoot(), "ui", "Screens", "Hud.gusj"))
        );
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var variable in file.RootElement.GetProperty("States")[0].GetProperty("Variables").EnumerateArray())
        {
            foreach (
                var property in variable
                    .EnumerateObject()
                    .Where(static p => p.Name.StartsWith("ValueAs", StringComparison.Ordinal))
            )
            {
                values[variable.GetProperty("Name").GetString()!] = property.Value.Clone();
            }
        }

        (float X, float Y, float W, float H) RectOf(string name)
        {
            var parent = values.TryGetValue(name + ".Parent", out var parentName)
                ? RectOf(parentName.GetString()!)
                : (X: 0f, Y: 0f, W: width, H: height);
            float Size(string prop) => values.TryGetValue(name + "." + prop, out var v) ? (float)v.GetDouble() : 0f;
            int IntVal(string prop) => values.TryGetValue(name + "." + prop, out var v) ? v.GetInt32() : 0;
            float Pos(string axis, float start, float len, float sz)
            {
                var u = IntVal(axis + "Units");
                var o = IntVal(axis + "Origin");
                var anchor =
                    u is 4 or 5 ? len
                    : u is 6 or 7 ? len / 2f
                    : 0f;
                return start + anchor + Size(axis) - (sz * o / 2f);
            }

            var ow = Size("Width");
            var oh = Size("Height");
            return (Pos("X", parent.X, parent.W, ow), Pos("Y", parent.Y, parent.H, oh), ow, oh);
        }

        static bool Overlaps((float X, float Y, float W, float H) a, (float X, float Y, float W, float H) b) =>
            a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H;

        static bool Contains((float X, float Y, float W, float H) outer, (float X, float Y, float W, float H) inner) =>
            inner.X >= outer.X
            && inner.Y >= outer.Y
            && inner.X + inner.W <= outer.X + outer.W
            && inner.Y + inner.H <= outer.Y + outer.H;

        var screen = (X: 0f, Y: 0f, W: (float)width, H: (float)height);
        var minimap = RectOf("Minimap");
        Assert.True(Contains(screen, minimap));

        string[] children = ["MinimapCanvas"];
        foreach (var child in children)
        {
            Assert.True(Contains(minimap, RectOf(child)), child);
        }

        for (var i = 0; i < children.Length; i++)
        {
            for (var j = i + 1; j < children.Length; j++)
            {
                Assert.False(Overlaps(RectOf(children[i]), RectOf(children[j])), $"{children[i]} / {children[j]}");
            }
        }

        foreach (
            var hudPart in new[]
            {
                "Vitals",
                "TargetFrame",
                "Chat",
                "QuestTracker",
                "HotbarWindow",
                "Notice",
                "BossFrame",
                "SpellsButton",
                "CharacterButton",
                "EquipmentButton",
                "InventoryButton",
                "PartyButton",
                "TradeButton",
                "SettingsButton",
            }
        )
        {
            Assert.False(Overlaps(minimap, RectOf(hudPart)), $"Minimap overlaps {hudPart}");
        }
    }

    private static ScreenList CreateScreens(
        ReplicaWorld world,
        ClientOptionsStore store,
        Func<ContentSnapshot> content
    ) =>
        new(
            HostTestKit.Session(HostTestKit.OnlineOptions()),
            new ClientRuntime(new ReplicaSynchronizer(world, ZoneId.Empty)),
            world,
            new ClientUiLocalPlayer { Key = Local, Name = "Hero" },
            content,
            store
        );

    private static ContentSnapshot SnapshotWithMaps()
    {
        var basic = ClientContentFixture.ItemSnapshot();
        var zone = new ZoneId(Guid.Parse("88888888-0000-4000-8000-000000000001"));
        var enabledMap = new MapContent(
            new MapDefinition
            {
                Layers = MapLayer.Defaults,
                Id = EnabledMapId,
                Zone = zone,
                Name = new LocalizationKey("map.town.name"),
                Bounds = new TileRect(0, 0, 20, 20),
                Environment = MapEnvironment.Default,
                Minimap = new MapMinimap(enabled: true),
            },
            []
        );
        var disabledMap = new MapContent(
            new MapDefinition
            {
                Layers = MapLayer.Defaults,
                Id = DisabledMapId,
                Zone = zone,
                Name = new LocalizationKey("map.maze.name"),
                Bounds = new TileRect(0, 0, 20, 20),
                Environment = MapEnvironment.Default,
                Minimap = new MapMinimap(enabled: false),
            },
            []
        );
        return new ContentSnapshot(
            basic.Revision,
            basic.SchemaVersion,
            basic.Definitions,
            new MapCatalog([enabledMap, disabledMap]),
            basic.Assets,
            basic.Rules,
            basic.Localization
        );
    }
}
