using System.Text.Json;
using CryBits.Client.Combat;
using CryBits.Client.Events;
using CryBits.Client.Party;
using CryBits.Client.Replication;
using CryBits.Client.Screens;
using CryBits.Client.Screens.Menus;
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
using CryBits.Gameplay.Shared.Registration;
using CryBits.Networking.Snapshots;
using CryBits.Rendering.Views;

namespace CryBits.Client.Tests.Screens.Target;

/// <summary>The HUD target display follows the selected or fought NPC, its live health, and hides when gone.</summary>
public sealed class TargetHudTests
{
    private static readonly GameRules Fighting = GameRules.Default with
    {
        FairPlay = GameRules.Default.FairPlay with { PlayersCanFight = true },
    };

    private static readonly EntityKey Local = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));
    private static readonly EntityKey FirstNpc = new(Guid.Parse("44444444-4444-4444-8444-444444444444"));
    private static readonly EntityKey SecondNpc = new(Guid.Parse("55555555-5555-4555-8555-555555555555"));

    private static readonly EntityKey Near = new(Guid.Parse("66666666-6666-4666-8666-666666666666"));
    private static readonly EntityKey Far = new(Guid.Parse("77777777-7777-4777-8777-777777777777"));
    private static readonly EntityKey Stranger = new(Guid.Parse("88888888-8888-4888-8888-888888888888"));

    [Fact]
    public void Hud_file_binds_the_target_display_by_name()
    {
        using var document = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ui", "Screens", "Hud.gusj"))
        );
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (
            var variable in document.RootElement.GetProperty("States")[0].GetProperty("Variables").EnumerateArray()
        )
        {
            var name = variable.GetProperty("Name").GetString()!;
            if (
                !variable.TryGetProperty("ValueAsString", out var text) || text.GetString() is not { Length: > 0 } value
            )
            {
                continue;
            }

            var parts = name.Split('.', 2);
            if (parts.Length == 2 && parts[1] is "ValueName" or "VisibleName" or "ActionName" or "ListName")
            {
                values[name] = value;
            }
        }

        Assert.Equal("target.visible", values["TargetFrame.VisibleName"]);
        Assert.Equal("hud.target_title", values["TargetTitle.ValueName"]);
        Assert.Equal("target.name", values["TargetName.ValueName"]);
        Assert.Equal("target.level", values["TargetLevel.ValueName"]);
        Assert.Equal("target.health_percent", values["TargetHealthBar.ValueName"]);
        Assert.Equal("target.health", values["TargetHealthText.ValueName"]);
    }

    [Fact]
    public void Target_texts_exist_in_English_and_Portuguese()
    {
        var sample = SampleRoot();
        string[] keys = ["ui.hud.target_title", "ui.hud.target_level", "ui.hud.target_health"];
        foreach (var locale in new[] { "en", "pt-BR" })
        {
            using var document = JsonDocument.Parse(
                File.ReadAllText(Path.Combine(sample, "localization", locale + ".json"))
            );
            var entries = document.RootElement.GetProperty("entries");
            foreach (var key in keys)
            {
                Assert.True(entries.TryGetProperty(key, out var text), $"{locale} has no '{key}'.");
                Assert.False(string.IsNullOrWhiteSpace(text.GetString()), $"{locale} '{key}' is blank.");
            }
        }
    }

    [Fact]
    public void Fighting_an_npc_shows_its_name_health_and_level_and_clears_on_death()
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
                        spawns: [LocalSpawn(4, 6), NpcSpawn(9, FirstNpc, ClientContentFixture.Spider, 5, 6, 40)],
                        map: ClientContentFixture.Map
                    )
                )
            ).Applied
        );
        screens.Update();

        Assert.False(screens.Bindings.Flags["target.visible"]());
        Assert.Equal(string.Empty, screens.Bindings.Values["target.name"]());
        Assert.Equal(string.Empty, screens.Bindings.Values["target.health"]());
        Assert.Equal(0d, screens.Bindings.Percents["target.health_percent"]());

        runtime.Publish(ClientEvent.Damage(101, Local, FirstNpc, 10, critical: false));
        screens.Update();

        Assert.True(screens.Bindings.Flags["target.visible"]());
        Assert.Equal(FirstNpc, screens.State<PlayerTarget>().Key);
        Assert.Equal("Forest spider", screens.Bindings.Values["target.name"]());
        Assert.Equal("Health 40/40", screens.Bindings.Values["target.health"]());
        Assert.Equal(100d, screens.Bindings.Percents["target.health_percent"]());
        Assert.Equal("Level 1", screens.Bindings.Values["target.level"]());
        Assert.Equal("Target", screens.Bindings.Values["hud.target_title"]());

        Assert.True(
            sync.Apply(
                SnapshotFactory.Decode(
                    SnapshotFactory.Encode(
                        2,
                        baselineSequence: 1,
                        updates: [SnapshotFactory.Update(9, ReplicaComponentMask.Vitals(10, 0, 40, 0))],
                        map: ClientContentFixture.Map
                    )
                )
            ).Applied
        );
        screens.Update();

        Assert.True(screens.Bindings.Flags["target.visible"]());
        Assert.Equal("Health 10/40", screens.Bindings.Values["target.health"]());
        Assert.Equal(25d, screens.Bindings.Percents["target.health_percent"]());

        Assert.True(
            sync.Apply(
                SnapshotFactory.Decode(
                    SnapshotFactory.Encode(
                        3,
                        baselineSequence: 2,
                        updates: [SnapshotFactory.Update(9, ReplicaComponentMask.Vitals(0, 0, 40, 0))],
                        map: ClientContentFixture.Map
                    )
                )
            ).Applied
        );
        screens.Update();

        Assert.False(screens.Bindings.Flags["target.visible"]());
        Assert.Equal(EntityKey.Empty, screens.State<PlayerTarget>().Key);
        Assert.Equal(string.Empty, screens.Bindings.Values["target.name"]());
        Assert.Equal(string.Empty, screens.Bindings.Values["target.health"]());
        Assert.Equal(0d, screens.Bindings.Percents["target.health_percent"]());
    }

    [Fact]
    public void Target_cycles_between_near_npcs_and_hides_when_the_target_leaves_range()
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
                        spawns:
                        [
                            LocalSpawn(4, 6),
                            NpcSpawn(9, FirstNpc, ClientContentFixture.Spider, 5, 6, 40),
                            NpcSpawn(10, SecondNpc, ClientContentFixture.Spider, 6, 6, 40),
                        ],
                        map: ClientContentFixture.Map
                    )
                )
            ).Applied
        );
        screens.Update();

        Assert.True(screens.State<PlayerTarget>().Cycle());
        Assert.Equal(FirstNpc, screens.State<PlayerTarget>().Key);
        Assert.True(screens.State<PlayerTarget>().Cycle());
        Assert.Equal(SecondNpc, screens.State<PlayerTarget>().Key);
        Assert.True(screens.State<PlayerTarget>().Select(FirstNpc));
        Assert.Equal(FirstNpc, screens.State<PlayerTarget>().Key);

        // The target moves beyond the HUD's range: the next frame hides and forgets it.
        Assert.True(
            sync.Apply(
                SnapshotFactory.Decode(
                    SnapshotFactory.Encode(
                        2,
                        baselineSequence: 1,
                        updates:
                        [
                            SnapshotFactory.Update(
                                9,
                                ReplicaComponentMask.Position(
                                    40,
                                    6,
                                    40 * WorldUnits.PerTile + 512,
                                    6 * WorldUnits.PerTile + 512,
                                    Direction.Left
                                )
                            ),
                        ],
                        map: ClientContentFixture.Map
                    )
                )
            ).Applied
        );
        screens.Update();

        Assert.False(screens.Bindings.Flags["target.visible"]());
        Assert.Equal(EntityKey.Empty, screens.State<PlayerTarget>().Key);
        Assert.Equal(string.Empty, screens.Bindings.Values["target.name"]());
    }

    [Fact]
    public void Attack_prefers_selected_target_when_in_reach_and_falls_back_to_nearest()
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
                        spawns:
                        [
                            LocalSpawn(4, 6),
                            NpcSpawn(9, FirstNpc, ClientContentFixture.Spider, 5, 6, 40),
                            NpcSpawn(10, SecondNpc, ClientContentFixture.Spider, 6, 6, 40),
                        ],
                        map: ClientContentFixture.Map
                    )
                )
            ).Applied
        );
        screens.Update();

        // Tab-select FirstNpc, then SecondNpc (2 tiles away, still within 2-tile attack reach).
        Assert.True(screens.State<PlayerTarget>().Cycle());
        Assert.Equal(FirstNpc, screens.State<PlayerTarget>().Key);
        Assert.True(screens.State<PlayerTarget>().Cycle());
        Assert.Equal(SecondNpc, screens.State<PlayerTarget>().Key);

        var chosen = screens.State<PlayerTarget>().ResolveAttack(2 * WorldUnits.PerTile, WeaponShape.Arc);
        Assert.NotNull(chosen);
        Assert.Equal(SecondNpc, chosen.Key);

        // Move SecondNpc out of attack reach (still inside HUD target range): attack falls back to nearest.
        Assert.True(
            sync.Apply(
                SnapshotFactory.Decode(
                    SnapshotFactory.Encode(
                        2,
                        baselineSequence: 1,
                        updates:
                        [
                            SnapshotFactory.Update(
                                10,
                                ReplicaComponentMask.Position(
                                    9,
                                    6,
                                    (9 * WorldUnits.PerTile) + 512,
                                    (6 * WorldUnits.PerTile) + 512,
                                    Direction.Left
                                )
                            ),
                        ],
                        map: ClientContentFixture.Map
                    )
                )
            ).Applied
        );
        screens.Update();

        Assert.Equal(SecondNpc, screens.State<PlayerTarget>().Key);
        var fallback = screens.State<PlayerTarget>().ResolveAttack(2 * WorldUnits.PerTile, WeaponShape.Arc);
        Assert.NotNull(fallback);
        Assert.Equal(FirstNpc, fallback.Key);
    }

    [Fact]
    public void Attack_target_choice_follows_the_weapon_shape()
    {
        var content = ClientContentFixture.StorySnapshot();
        var world = new ReplicaWorld { CurrentMap = ClientContentFixture.Map };
        var player = new ClientUiLocalPlayer { Key = Local, Name = "Hero" };
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: Local);
        var runtime = new ClientRuntime(sync);
        var session = HostTestKit.Session(HostTestKit.OnlineOptions());
        var screens = new ScreenList(session, runtime, world, player, () => content);

        // FirstNpc is diagonally closer; SecondNpc is straight below, farther away.
        Assert.True(
            sync.Apply(
                SnapshotFactory.Decode(
                    SnapshotFactory.Encode(
                        1,
                        keyframe: true,
                        spawns:
                        [
                            LocalSpawn(4, 6),
                            NpcSpawn(9, FirstNpc, ClientContentFixture.Spider, 5, 7, 40),
                            NpcSpawn(10, SecondNpc, ClientContentFixture.Spider, 4, 8, 40),
                        ],
                        map: ClientContentFixture.Map
                    )
                )
            ).Applied
        );
        screens.Update();

        Assert.Equal(
            FirstNpc,
            screens.State<PlayerTarget>().ResolveAttack(2 * WorldUnits.PerTile, shape: WeaponShape.Arc)?.Key
        );
        Assert.Equal(
            SecondNpc,
            screens.State<PlayerTarget>().ResolveAttack(2 * WorldUnits.PerTile, shape: WeaponShape.Line)?.Key
        );
    }

    [Fact]
    public void Attack_target_choice_ignores_a_target_behind_a_wall()
    {
        ReplicaEntity? Choose(ContentSnapshot content)
        {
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
                            spawns: [LocalSpawn(4, 6), NpcSpawn(9, FirstNpc, ClientContentFixture.Spider, 6, 6, 40)],
                            map: ClientContentFixture.Map
                        )
                    )
                ).Applied
            );
            screens.Update();
            return screens.State<PlayerTarget>().ResolveAttack(2 * WorldUnits.PerTile, WeaponShape.Arc);
        }

        Assert.NotNull(Choose(ClientContentFixture.StorySnapshot()));
        Assert.Null(Choose(ClientContentFixture.StorySnapshotWithBlockedTile(5, 6)));
    }

    [Fact]
    public void Taking_damage_does_not_steal_an_active_target_selection()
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
                        spawns:
                        [
                            LocalSpawn(4, 6),
                            NpcSpawn(9, FirstNpc, ClientContentFixture.Spider, 5, 6, 40),
                            NpcSpawn(10, SecondNpc, ClientContentFixture.Spider, 6, 6, 40),
                        ],
                        map: ClientContentFixture.Map
                    )
                )
            ).Applied
        );
        screens.Update();

        Assert.True(screens.State<PlayerTarget>().Select(SecondNpc));
        runtime.Publish(ClientEvent.Damage(101, FirstNpc, Local, 5, critical: false));
        screens.Update();
        Assert.Equal(SecondNpc, screens.State<PlayerTarget>().Key);

        screens.State<PlayerTarget>().Clear();
        runtime.Publish(ClientEvent.Damage(102, FirstNpc, Local, 5, critical: false));
        screens.Update();
        Assert.Equal(FirstNpc, screens.State<PlayerTarget>().Key);
    }

    [Fact]
    public void Ally_keys_walk_the_party_and_attacks_leave_friends_alone()
    {
        var content = ClientContentFixture.StorySnapshot(Fighting);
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
                        spawns:
                        [
                            LocalSpawn(4, 6),
                            NpcSpawn(9, FirstNpc, ClientContentFixture.Spider, 6, 6, 40),
                            PlayerSpawn(11, Near, 5, 6),
                            PlayerSpawn(12, Far, 8, 6),
                            PlayerSpawn(13, Stranger, 4, 7),
                        ],
                        map: ClientContentFixture.Map
                    )
                )
            ).Applied
        );
        var target = screens.State<PlayerTarget>();
        runtime.Publish(
            ClientEvent.PartyRoster(
                100,
                Local,
                [
                    new ClientPartyMember(Local, "Hero", 100, 100),
                    new ClientPartyMember(Far, "Far", 100, 100),
                    new ClientPartyMember(Near, "Near", 100, 100),
                ]
            )
        );
        screens.Update();

        // Party order, not distance, and never the stranger.
        Assert.True(target.CycleAlly());
        Assert.Equal(Far, target.Key);
        Assert.True(target.CycleAlly());
        Assert.Equal(Near, target.Key);
        Assert.True(target.CycleAlly());
        Assert.Equal(Far, target.Key);

        // The healer's own damage does not pull the choice off a friend, and a swing never picks one.
        runtime.Publish(ClientEvent.Damage(101, Local, FirstNpc, 5, critical: false));
        screens.Update();
        Assert.Equal(Far, target.Key);
        Assert.True(target.Select(Near));
        Assert.Equal(Stranger, target.ResolveAttack(2 * WorldUnits.PerTile, WeaponShape.Arc)?.Key);
        Assert.Equal(FirstNpc, target.ResolveAttack(2 * WorldUnits.PerTile, WeaponShape.Arc, monstersOnly: true)?.Key);

        // Enemy cycling skips the party.
        Assert.True(target.Cycle());
        Assert.NotEqual(Near, target.Key);
        Assert.NotEqual(Far, target.Key);

        target.Clear();
        Assert.Equal(EntityKey.Empty, target.Key);
    }

    [Fact]
    public void Signing_in_again_forgets_the_old_party_and_a_warp_does_not()
    {
        var content = ClientContentFixture.StorySnapshot();
        var world = new ReplicaWorld { CurrentMap = ClientContentFixture.Map };
        var player = new ClientUiLocalPlayer { Key = Local, Name = "Hero" };
        var sync = new ReplicaSynchronizer(world, SnapshotFactory.Zone, localPlayerKey: Local);
        var runtime = new ClientRuntime(sync);
        var session = HostTestKit.Session(HostTestKit.OnlineOptions());
        var screens = new ScreenList(session, runtime, world, player, () => content);
        var party = screens.State<PartyRoster>();
        runtime.Publish(
            ClientEvent.PartyRoster(
                100,
                Local,
                [new ClientPartyMember(Local, "Hero", 100, 100), new ClientPartyMember(Near, "Near", 100, 100)]
            )
        );
        screens.Update();

        runtime.Publish(ClientEvent.ReplicaReset(101));
        screens.Update();
        Assert.True(party.Contains(Near));

        screens.Get<MenusWindow>().LogIn("hero", "password");
        screens.Update();
        Assert.Empty(screens.State<PartyRoster>().Others);
    }

    [Fact]
    public void A_stranger_chosen_as_an_ally_is_not_swung_at()
    {
        var content = ClientContentFixture.StorySnapshot(Fighting);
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
                        spawns: [LocalSpawn(4, 6), PlayerSpawn(13, Stranger, 4, 7)],
                        map: ClientContentFixture.Map
                    )
                )
            ).Applied
        );
        screens.Update();
        var target = screens.State<PlayerTarget>();

        Assert.True(target.CycleAlly());
        Assert.Equal(Stranger, target.Key);
        Assert.Null(target.ResolveAttack(2 * WorldUnits.PerTile, WeaponShape.Arc));

        // Choosing the same player as anyone else means they can be attacked.
        Assert.True(target.Select(Stranger));
        Assert.Equal(Stranger, target.ResolveAttack(2 * WorldUnits.PerTile, WeaponShape.Arc)?.Key);
    }

    [Fact]
    public void No_player_is_picked_unasked_where_players_cannot_fight()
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
                        spawns: [LocalSpawn(4, 6), PlayerSpawn(13, Stranger, 4, 7)],
                        map: ClientContentFixture.Map
                    )
                )
            ).Applied
        );
        screens.Update();

        Assert.Null(screens.State<PlayerTarget>().ResolveAttack(2 * WorldUnits.PerTile, WeaponShape.Arc));
    }

    private static EntitySpawnSnapshot PlayerSpawn(uint alias, EntityKey key, int tileX, int tileY) =>
        SnapshotFactory.Spawn(
            alias,
            key,
            EntityKind.Player,
            SnapshotFactory.Set(
                (
                    ComponentId.Position,
                    SnapshotFactory.Position(
                        tileX,
                        tileY,
                        (tileX * WorldUnits.PerTile) + 512,
                        (tileY * WorldUnits.PerTile) + 512,
                        Direction.Down
                    )
                ),
                (ComponentId.Movement, SnapshotFactory.Movement()),
                (
                    RpgShared.Model.Components.NumberOf<Gameplay.Shared.Vitals.VitalPools>(),
                    SnapshotFactory.Vitals(100, 50, 100, 50)
                ),
                (
                    RpgShared.Model.Components.NumberOf<Appearance>(),
                    SnapshotFactory.Appearance(Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)
                ),
                (
                    RpgShared.Model.Components.NumberOf<PlayerProfile>(),
                    SnapshotFactory.Profile(Guid.Parse("33333333-3333-3333-3333-333333333333"), "Ally")
                )
            )
        );

    private static EntitySpawnSnapshot LocalSpawn(int tileX, int tileY) =>
        SnapshotFactory.Spawn(
            4,
            Local,
            EntityKind.Player,
            SnapshotFactory.Set(
                (
                    ComponentId.Position,
                    SnapshotFactory.Position(
                        tileX,
                        tileY,
                        (tileX * WorldUnits.PerTile) + 512,
                        (tileY * WorldUnits.PerTile) + 512,
                        Direction.Down
                    )
                ),
                (ComponentId.Movement, SnapshotFactory.Movement()),
                (
                    RpgShared.Model.Components.NumberOf<Gameplay.Shared.Vitals.VitalPools>(),
                    SnapshotFactory.Vitals(100, 50, 100, 50)
                ),
                (
                    RpgShared.Model.Components.NumberOf<Appearance>(),
                    SnapshotFactory.Appearance(Guid.Parse("22222222-2222-2222-2222-222222222222"), 3, 1, 2, 3)
                ),
                (
                    RpgShared.Model.Components.NumberOf<PlayerProfile>(),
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
                    ComponentId.Position,
                    SnapshotFactory.Position(
                        tileX,
                        tileY,
                        (tileX * WorldUnits.PerTile) + 512,
                        (tileY * WorldUnits.PerTile) + 512,
                        Direction.Left
                    )
                ),
                (ComponentId.Movement, SnapshotFactory.Movement()),
                (
                    RpgShared.Model.Components.NumberOf<Gameplay.Shared.Vitals.VitalPools>(),
                    SnapshotFactory.Vitals(hp, 0, 40, 0)
                ),
                (
                    RpgShared.Model.Components.NumberOf<Appearance>(),
                    SnapshotFactory.Appearance(Guid.Parse("22222222-2222-2222-2222-222222222222"), 0, 0, 0, 0)
                ),
                (RpgShared.Model.Components.NumberOf<Gameplay.Shared.Ai.NpcState>(), npcState)
            )
        );
    }

    private static string SampleRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, "samples", "StarterGame");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("samples/StarterGame was not found above the test output.");
    }
}
