using CryBits.Client.Events;
using CryBits.Client.Replication;
using CryBits.Client.Screens;
using CryBits.Client.Session;
using CryBits.Client.Startup;
using CryBits.Client.Tests.Replication;
using CryBits.Content.Definitions;
using CryBits.Contracts.Common;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Networking.Snapshots;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Screens.Boss;

/// <summary>The boss bar shows only while a boss is being fought, with its phase.</summary>
public sealed class BossBarTests
{
    private static readonly EntityKey Local = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));
    private static readonly EntityKey Boss = new(Guid.Parse("44444444-4444-4444-8444-444444444444"));

    [Fact]
    public void A_hurt_boss_shows_its_name_health_and_phase()
    {
        var content = ClientContentFixture.StorySnapshot();
        var world = new ReplicaWorld { CurrentMap = ClientContentFixture.Map };
        var player = new ClientUiLocalPlayer { Key = Local, Name = "Hero" };
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: Local);
        var runtime = new ClientRuntime(sync);
        var session = HostTestKit.Session(HostTestKit.OnlineOptions());
        var screens = new ScreenList(session, runtime, world, player, () => content);
        Assert.True(
            sync.Apply(
                SnapshotFactory.Decode(
                    SnapshotFactory.Encode(
                        1,
                        keyframe: true,
                        spawns: [LocalSpawn(4, 6), NpcSpawn(9, Boss, ClientContentFixture.Ogre, 5, 6, 40)],
                        map: ClientContentFixture.Map
                    )
                )
            ).Applied
        );
        screens.Update();

        // At full health nobody is fighting it.
        Assert.False(screens.Bindings.Flags["boss.visible"]());

        Hurt(sync, screens, sequence: 2, hp: 30);
        Assert.True(screens.Bindings.Flags["boss.visible"]());
        Assert.Equal("Ogre", screens.Bindings.Values["boss.name"]());
        Assert.Equal("Health 30/40", screens.Bindings.Values["boss.health"]());
        Assert.Equal("Phase 1 of 3", screens.Bindings.Values["boss.phase"]());
        Assert.Equal(75d, screens.Bindings.Percents["boss.health_percent"]());

        // What the boss shouts is also the large notice; what others say is not.
        runtime.Publish(ClientEvent.Chat(101, Boss, ChatChannel.Local, "Stand back!"));
        screens.Update();
        Assert.Equal("Stand back!", screens.Bindings.Values["game.notice"]());

        // So is a boss's refusal of its loot, which comes as a system line.
        runtime.Publish(ClientEvent.Chat(102, Boss, ChatChannel.System, "No more today."));
        screens.Update();
        Assert.Equal("No more today.", screens.Bindings.Values["game.notice"]());

        Hurt(sync, screens, sequence: 3, hp: 10);
        Assert.Equal("Phase 3 of 3", screens.Bindings.Values["boss.phase"]());

        Hurt(sync, screens, sequence: 4, hp: 0);
        Assert.False(screens.Bindings.Flags["boss.visible"]());
    }

    private static void Hurt(ReplicaSynchronizer sync, ScreenList screens, uint sequence, int hp)
    {
        Assert.True(
            sync.Apply(
                SnapshotFactory.Decode(
                    SnapshotFactory.Encode(
                        sequence,
                        baselineSequence: sequence - 1,
                        updates: [SnapshotFactory.Update(9, ReplicaComponentMask.Vitals(hp, 0, 40, 0))],
                        map: ClientContentFixture.Map
                    )
                )
            ).Applied
        );
        screens.Update();
    }

    private static EntitySpawnSnapshot LocalSpawn(int tileX, int tileY) =>
        SnapshotFactory.Spawn(
            4,
            Local,
            EntityKind.Player,
            SnapshotFactory.Set(
                (
                    SnapshotComponentId.Position,
                    SnapshotFactory.Position(
                        tileX,
                        tileY,
                        (tileX * WorldUnits.PerTile) + 512,
                        (tileY * WorldUnits.PerTile) + 512,
                        Direction.Down
                    )
                ),
                (SnapshotComponentId.Movement, SnapshotFactory.Movement()),
                (
                    Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<Gameplay.Shared.Vitals.VitalPools>(),
                    SnapshotFactory.Vitals(100, 50, 100, 50)
                ),
                (
                    SnapshotComponentId.Appearance,
                    SnapshotFactory.Appearance(Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)
                ),
                (
                    Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<Gameplay.Shared.Characters.PlayerProfile>(),
                    SnapshotFactory.Profile(Guid.Parse("33333333-3333-3333-3333-333333333333"), "Hero")
                )
            )
        );

    private static EntitySpawnSnapshot NpcSpawn(
        uint alias,
        EntityKey key,
        ContentId<NpcDefinition> definition,
        int tileX,
        int tileY,
        int hp
    )
    {
        var npcState = new byte[28];
        definition.Value.TryWriteBytes(npcState);
        return SnapshotFactory.Spawn(
            alias,
            key,
            EntityKind.Npc,
            SnapshotFactory.Set(
                (
                    SnapshotComponentId.Position,
                    SnapshotFactory.Position(
                        tileX,
                        tileY,
                        (tileX * WorldUnits.PerTile) + 512,
                        (tileY * WorldUnits.PerTile) + 512,
                        Direction.Left
                    )
                ),
                (SnapshotComponentId.Movement, SnapshotFactory.Movement()),
                (
                    Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<Gameplay.Shared.Vitals.VitalPools>(),
                    SnapshotFactory.Vitals(hp, 0, 40, 0)
                ),
                (
                    SnapshotComponentId.Appearance,
                    SnapshotFactory.Appearance(Guid.Parse("22222222-2222-2222-2222-222222222222"), 0, 0, 0, 0)
                ),
                (
                    Gameplay.Shared.Registration.RpgShared.Model.Components.NumberOf<Gameplay.Shared.Ai.NpcState>(),
                    npcState
                )
            )
        );
    }
}
