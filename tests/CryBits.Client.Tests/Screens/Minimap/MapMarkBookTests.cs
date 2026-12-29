using CryBits.Client.Events;
using CryBits.Client.Maps;
using CryBits.Client.Replication;
using CryBits.Client.Screens;
using CryBits.Client.Session;
using CryBits.Client.Startup;
using CryBits.Client.Tests.Replication;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Rules;
using CryBits.Contracts.Components;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Networking.Snapshots;
using CryBits.Rendering.Map;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Screens.Minimap;

/// <summary>What the minimap marks, from what the server told and what is on screen.</summary>
public sealed class MapMarkBookTests
{
    private static readonly EntityKey Local = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));

    [Fact]
    public void Told_characters_take_the_most_useful_shape_and_marks_of_another_map_are_left_out()
    {
        var (screens, runtime, _) = Enter(ClientContentFixture.StorySnapshot());
        var minimap = screens.Get<MinimapWindow>();
        runtime.Publish(
            ClientEvent.MapMarked(
                1,
                ClientContentFixture.Map,
                [
                    new MapMark(MapMarkKind.Character, ClientContentFixture.Merchant.Value, 1024, 1024, string.Empty),
                    new MapMark(MapMarkKind.Character, ClientContentFixture.Villager.Value, 2048, 1024, string.Empty),
                    new MapMark(MapMarkKind.Character, ClientContentFixture.Elder.Value, 3072, 1024, string.Empty),
                    new MapMark(MapMarkKind.Party, Guid.NewGuid(), 4096, 1024, string.Empty),
                    new MapMark(MapMarkKind.Death, Guid.Empty, 5120, 1024, string.Empty),
                ]
            )
        );
        screens.Update();

        var marks = minimap.Marks.Collect(npc => npc == ClientContentFixture.Elder ? "!" : string.Empty);

        Assert.Equal(
            [
                MinimapMarkKind.Shop,
                MinimapMarkKind.Friendly,
                MinimapMarkKind.QuestOffer,
                MinimapMarkKind.Party,
                MinimapMarkKind.Death,
            ],
            marks.Select(static mark => mark.Kind)
        );

        runtime.Publish(
            ClientEvent.MapMarked(
                2,
                new MapId(Guid.NewGuid()),
                [new MapMark(MapMarkKind.Party, Guid.NewGuid(), 1024, 1024, string.Empty)]
            )
        );
        screens.Update();
        Assert.Empty(minimap.Marks.Collect(null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Monsters_nearby_are_marked_only_when_the_game_allows_it(bool allowed)
    {
        var story = ClientContentFixture.StorySnapshot();
        var content = new ContentSnapshot(
            story.Revision,
            story.SchemaVersion,
            story.Definitions,
            story.Maps,
            story.Assets,
            story.Rules with
            {
                Map = new MapRules(allowed),
            },
            story.Localization
        );
        var (screens, _, synchronizer) = Enter(content);
        synchronizer.Apply(
            SnapshotFactory.Decode(
                SnapshotFactory.Encode(
                    snapshotSequence: 2,
                    keyframe: true,
                    serverTick: 2,
                    spawns:
                    [
                        SnapshotFactory.PlayerSpawn(1, Local, 5, 5),
                        Npc(2, ClientContentFixture.Spider, 6, 5, hp: 40),
                        Npc(3, ClientContentFixture.Ogre, 7, 5, hp: 40),
                        Npc(4, ClientContentFixture.Spider, 8, 5, hp: 0),
                        Npc(5, ClientContentFixture.Merchant, 9, 5, hp: 40),
                    ],
                    zone: SnapshotFactory.Zone,
                    map: ClientContentFixture.Map
                )
            )
        );
        screens.Update();

        var kinds = screens.Get<MinimapWindow>().Marks.Collect(null).Select(static mark => mark.Kind).Order();

        Assert.Equal(allowed ? [MinimapMarkKind.Enemy, MinimapMarkKind.Boss] : [], kinds);
    }

    [Fact]
    public void Told_notes_are_drawn_as_flags_and_found_by_the_place_chosen()
    {
        var (screens, runtime, _) = Enter(ClientContentFixture.StorySnapshot());
        var book = screens.Get<MinimapWindow>().Marks;
        runtime.Publish(
            ClientEvent.MapMarked(
                1,
                ClientContentFixture.Map,
                [new MapMark(MapMarkKind.Note, Guid.Empty, 1024, 1024, "Herbs")]
            )
        );
        screens.Update();

        Assert.Equal(MinimapMarkKind.Own, Assert.Single(book.Collect(null)).Kind);
        Assert.Equal("Herbs", book.NoteNear(new WorldPosition(1500, 1100), 512)?.Text);
        Assert.Null(book.NoteNear(new WorldPosition(3000, 1024), 512));
    }

    private static (ScreenList Screens, ClientRuntime Runtime, ReplicaSynchronizer Synchronizer) Enter(
        ContentSnapshot content
    )
    {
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
        synchronizer.Apply(
            SnapshotFactory.Decode(
                SnapshotFactory.Encode(
                    snapshotSequence: 1,
                    keyframe: true,
                    serverTick: 1,
                    spawns: [SnapshotFactory.PlayerSpawn(1, Local, 5, 5)],
                    zone: SnapshotFactory.Zone,
                    map: ClientContentFixture.Map
                )
            )
        );
        screens.Update();
        return (screens, runtime, synchronizer);
    }

    private static EntitySpawnSnapshot Npc(uint alias, ContentId<NpcDefinition> definition, int x, int y, int hp)
    {
        var state = new byte[28];
        definition.Value.TryWriteBytes(state);
        return SnapshotFactory.Spawn(
            alias,
            new EntityKey(Guid.NewGuid()),
            EntityKind.Npc,
            SnapshotFactory.Set(
                (
                    ComponentId.Position,
                    SnapshotFactory.Position(x, y, (x * 1024) + 512, (y * 1024) + 512, Direction.Left)
                ),
                (ComponentId.Movement, SnapshotFactory.Movement()),
                (
                    RpgShared.Model.Components.NumberOf<Gameplay.Shared.Vitals.VitalPools>(),
                    SnapshotFactory.Vitals(hp, 0, 40, 0)
                ),
                (
                    RpgShared.Model.Components.NumberOf<Appearance>(),
                    SnapshotFactory.Appearance(Guid.NewGuid(), 0, 0, 0, 0)
                ),
                (RpgShared.Model.Components.NumberOf<Gameplay.Shared.Ai.NpcState>(), state)
            )
        );
    }
}
