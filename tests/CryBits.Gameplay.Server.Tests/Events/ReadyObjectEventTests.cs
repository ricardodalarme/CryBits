using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Maps;
using CryBits.Content.Rules;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Services;
using CryBits.Gameplay.Server.Tests.Dialogues;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Events;

/// <summary>Proves the event patterns used by ready-made chests, pickups, teleporters, beds and shrines.</summary>
public sealed class ReadyObjectEventTests
{
    private static readonly MapId FarZoneMap = new(Guid.Parse("a0000000-0000-4000-8000-0000000000f1"));
    private static readonly ZoneId FarZone = new(Guid.Parse("90000000-0000-4000-8000-0000000000f2"));

    private static readonly ContentId<EventDefinition> DailyChestId = new(
        Guid.Parse("e8000000-0000-4000-8000-000000000001")
    );
    private static readonly ContentId<EventDefinition> SharedChestId = new(
        Guid.Parse("e8000000-0000-4000-8000-000000000002")
    );
    private static readonly ContentId<EventDefinition> LockedChestId = new(
        Guid.Parse("e8000000-0000-4000-8000-000000000003")
    );
    private static readonly ContentId<EventDefinition> PickupId = new(
        Guid.Parse("e8000000-0000-4000-8000-000000000004")
    );
    private static readonly ContentId<EventDefinition> RestId = new(Guid.Parse("e8000000-0000-4000-8000-000000000005"));
    private static readonly ContentId<EventDefinition> ShrineId = new(
        Guid.Parse("e8000000-0000-4000-8000-000000000006")
    );
    private static readonly ContentId<EventDefinition> TeleporterId = new(
        Guid.Parse("e8000000-0000-4000-8000-000000000007")
    );
    private static readonly ContentId<EventDefinition> MonsterGateId = new(
        Guid.Parse("e8000000-0000-4000-8000-000000000008")
    );
    private static readonly ContentId<EventDefinition> LadderId = new(
        Guid.Parse("e8000000-0000-4000-8000-000000000009")
    );
    private static readonly ContentId<EventDefinition> HiddenPassageId = new(
        Guid.Parse("e8000000-0000-4000-8000-00000000000a")
    );

    [Fact]
    public void A_daily_chest_pays_once_per_day_for_each_player_and_reopens_the_next_day()
    {
        var day = new TestDay { Today = 10 };
        var zone = CreateZone(day);
        var alice = AddPlayer(zone, 1, new TilePosition(2, 3));
        var bob = AddPlayer(zone, 2, new TilePosition(2, 3));
        Step(zone, 1, 8);

        InteractAndFinish(zone, alice, placement: 0, startTick: 10);
        Assert.Equal(5, DialogueQuestTestKit.Quantity(zone, alice, DialogueQuestTestKit.Gold));
        Assert.Equal(1, zone.World.Read<EventViews>(alice).PageOf(0));
        Assert.Equal(0, zone.World.Read<EventViews>(bob).PageOf(0));

        InteractAndFinish(zone, alice, placement: 0, startTick: 20);
        Assert.Equal(5, DialogueQuestTestKit.Quantity(zone, alice, DialogueQuestTestKit.Gold));

        InteractAndFinish(zone, bob, placement: 0, startTick: 30);
        Assert.Equal(5, DialogueQuestTestKit.Quantity(zone, bob, DialogueQuestTestKit.Gold));

        day.Today = 11;
        Step(zone, 40, 8);
        Assert.Equal(0, zone.World.Read<EventViews>(alice).PageOf(0));

        InteractAndFinish(zone, alice, placement: 0, startTick: 50);
        Assert.Equal(10, DialogueQuestTestKit.Quantity(zone, alice, DialogueQuestTestKit.Gold));
    }

    [Fact]
    public void A_shared_chest_pays_only_the_first_player_even_on_the_same_tick()
    {
        var zone = CreateZone();
        var alice = AddPlayer(zone, 1, new TilePosition(3, 3));
        var bob = AddPlayer(zone, 2, new TilePosition(3, 3));
        Step(zone, 1, 8);

        zone.Face(alice, new TilePosition(3, 2));
        zone.Face(bob, new TilePosition(3, 2));
        zone.AddCommand(new PlayerCommand<UseEvent>(alice, 1, new UseEvent(1)));
        zone.AddCommand(new PlayerCommand<UseEvent>(bob, 1, new UseEvent(1)));
        Step(zone, 10, 8);

        var total =
            DialogueQuestTestKit.Quantity(zone, alice, DialogueQuestTestKit.Gold)
            + DialogueQuestTestKit.Quantity(zone, bob, DialogueQuestTestKit.Gold);
        Assert.Equal(15, total);
        Assert.Equal(1, zone.World.Read<EventViews>(alice).PageOf(1));
        Assert.Equal(1, zone.World.Read<EventViews>(bob).PageOf(1));
    }

    [Fact]
    public void A_locked_chest_refuses_without_its_key_and_opens_once_the_key_is_carried()
    {
        var zone = CreateZone();
        var player = AddPlayer(zone, 1, new TilePosition(4, 3));
        Step(zone, 1, 8);

        InteractAndFinish(zone, player, placement: 2, startTick: 10);
        Assert.Equal(0, DialogueQuestTestKit.Quantity(zone, player, DialogueQuestTestKit.Blade));
        Assert.Equal(0, zone.World.Read<EventViews>(player).PageOf(2));

        // Walk onto the key pickup at (5, 2) to get Pelt (the key), then open the locked chest at (4, 2).
        zone.MoveTo(player, new TilePosition(5, 2));
        Step(zone, 20, 8);
        Assert.Equal(1, DialogueQuestTestKit.Quantity(zone, player, DialogueQuestTestKit.Pelt));

        zone.MoveTo(player, new TilePosition(4, 3));
        Step(zone, 30, 8);
        Assert.Equal(1, zone.World.Read<EventViews>(player).PageOf(2));

        InteractAndFinish(zone, player, placement: 2, startTick: 40);
        Assert.Equal(1, DialogueQuestTestKit.Quantity(zone, player, DialogueQuestTestKit.Blade));
        Assert.Equal(2, zone.World.Read<EventViews>(player).PageOf(2));

        InteractAndFinish(zone, player, placement: 2, startTick: 50);
        Assert.Equal(1, DialogueQuestTestKit.Quantity(zone, player, DialogueQuestTestKit.Blade));
    }

    [Fact]
    public void A_pickup_vanishes_when_taken_pays_once_per_cycle_and_reappears_after_its_delay()
    {
        var zone = CreateZone();
        var alice = AddPlayer(zone, 1, new TilePosition(5, 3));
        var bob = AddPlayer(zone, 2, new TilePosition(5, 3));
        Step(zone, 1, 8);

        // Both step onto the 2-second (60-tick) pickup on the same tick; only one gets it.
        zone.MoveTo(alice, new TilePosition(5, 2));
        zone.MoveTo(bob, new TilePosition(5, 2));
        Step(zone, 10, 8);

        Assert.Equal(
            1,
            DialogueQuestTestKit.Quantity(zone, alice, DialogueQuestTestKit.Pelt)
                + DialogueQuestTestKit.Quantity(zone, bob, DialogueQuestTestKit.Pelt)
        );
        Assert.Equal(1, zone.World.Read<EventViews>(alice).PageOf(3));

        zone.MoveTo(alice, new TilePosition(5, 3));
        Step(zone, 20, 10);
        Assert.Equal(1, zone.World.Read<EventViews>(alice).PageOf(3));

        // After 60 ticks from tick 10 (tick >= 70), the pickup reappears.
        Step(zone, 65, 12);
        Assert.Equal(0, zone.World.Read<EventViews>(alice).PageOf(3));

        zone.MoveTo(alice, new TilePosition(5, 2));
        Step(zone, 80, 4);
        Assert.Equal(
            2,
            DialogueQuestTestKit.Quantity(zone, alice, DialogueQuestTestKit.Pelt)
                + DialogueQuestTestKit.Quantity(zone, bob, DialogueQuestTestKit.Pelt)
        );
    }

    [Fact]
    public void A_bed_restores_health_and_mana_and_a_shrine_becomes_the_respawn_place()
    {
        var zone = CreateZone();
        var player = AddPlayer(zone, 1, new TilePosition(6, 3), hp: 10);
        Step(zone, 1, 8);

        InteractAndFinish(zone, player, placement: 4, startTick: 10);
        var vitals = zone.World.Read<VitalPools>(player);
        Assert.Equal(vitals.MaxHp, vitals.Hp);
        Assert.Equal(vitals.MaxMp, vitals.Mp);

        // Bind to the shrine at (7, 2), which blocks (7, 2), then die far away at (1, 1).
        Move(zone, player, new TilePosition(7, 3));
        Step(zone, 20, 4);
        InteractAndFinish(zone, player, placement: 5, startTick: 25);

        Move(zone, player, new TilePosition(1, 1));
        using (var write = zone.World.Write<VitalPools>(player))
        {
            write.Value = write.Value with { Hp = 0 };
        }

        for (var tick = 40; tick < 160; tick++)
        {
            zone.RunPhase(SystemPhase.Simulation, tick);
            zone.RunPhase(SystemPhase.PostSimulation, tick);
        }

        Assert.False(zone.World.Read<VitalPools>(player).IsDead);
        Assert.Equal(new TilePosition(7, 1), zone.World.Read<Position>(player).Tile);
    }

    [Fact]
    public void A_teleporter_to_another_zone_requests_a_zone_transfer()
    {
        var zone = CreateZone();
        var player = AddPlayer(zone, 1, new TilePosition(8, 3));
        zone.World.Add(player, default(ZoneTransfer));
        Step(zone, 1, 8);

        zone.MoveTo(player, new TilePosition(8, 2));
        Step(zone, 10, 4);

        var transfer = zone.World.Read<ZoneTransfer>(player);
        Assert.True(transfer.HasTarget);
        Assert.Equal(FarZone, transfer.TargetZone);
        Assert.Equal(FarZoneMap, transfer.TargetMap);
        Assert.Equal(new TilePosition(4, 5), transfer.TargetPosition);
    }

    [Fact]
    public void A_monster_gate_stays_closed_while_monsters_live_ignores_landmarks_and_opens_when_cleared()
    {
        var zone = CreateZone();
        var player = AddPlayer(zone, 1, new TilePosition(9, 3));
        // DialogueQuestTestKit.Speaker is a talk/shop landmark; DialogueQuestTestKit.Wolf is a monster.
        _ = zone.AddNpc(101, new TilePosition(1, 5), DialogueQuestTestKit.Speaker);
        var wolf = zone.AddNpc(102, new TilePosition(2, 5), DialogueQuestTestKit.Wolf, hp: 10);

        Step(zone, 1, 8);
        Assert.Equal(0, zone.World.Read<EventViews>(player).PageOf(7));

        using (var kill = zone.World.Write<VitalPools>(wolf))
        {
            kill.Value = kill.Value with { Hp = 0 };
        }

        Step(zone, 10, 8);
        Assert.Equal(1, zone.World.Read<EventViews>(player).PageOf(7));
    }

    [Fact]
    public void A_ladder_warps_on_talk_and_a_hidden_passage_reveals_only_to_the_player_who_steps_in()
    {
        var zone = CreateZone();
        var alice = AddPlayer(zone, 1, new TilePosition(8, 3));
        var bob = AddPlayer(zone, 2, new TilePosition(7, 3));
        Step(zone, 1, 8);

        // Stepping into the hidden passage at (8, 4) uncovers page 1 for Alice while Bob still sees page 0.
        Move(zone, alice, new TilePosition(8, 4));
        Step(zone, 10, 8);
        Assert.Equal(1, zone.World.Read<EventViews>(alice).PageOf(9));
        Assert.Equal(0, zone.World.Read<EventViews>(bob).PageOf(9));

        // Climbing the ladder at (9, 4) moves Alice to (2, 4) on Talk, not by merely standing near it.
        Move(zone, alice, new TilePosition(9, 3));
        Step(zone, 20, 4);
        Assert.Equal(new TilePosition(9, 3), zone.World.Read<Position>(alice).Tile);

        InteractAndFinish(zone, alice, placement: 8, startTick: 30);
        Assert.Equal(new TilePosition(2, 4), zone.World.Read<Position>(alice).Tile);
    }

    private static EntityHandle AddPlayer(DialogueQuestZone zone, int key, TilePosition tile, int hp = 100) =>
        zone.AddPlayer(key, tile, hp: hp);

    private static void Move(DialogueQuestZone zone, EntityHandle player, TilePosition tile)
    {
        var from = zone.World.Read<Position>(player);
        zone.MoveTo(player, tile);
        var to = zone.World.Read<Position>(player);
        zone.Spatial.Move(player, in from, in to, collidable: false);
    }

    private static void Step(DialogueQuestZone zone, long fromTick, int count)
    {
        for (var i = 0; i < count; i++)
        {
            zone.RunPhase(SystemPhase.Simulation, fromTick + i);
            zone.RunPhase(SystemPhase.PostSimulation, fromTick + i);
        }
    }

    private static void InteractAndFinish(DialogueQuestZone zone, EntityHandle player, int placement, long startTick)
    {
        var map = zone.Content.Maps.Items[0].Definition;
        zone.Face(player, map.Events[placement].Position);
        zone.AddCommand(new PlayerCommand<UseEvent>(player, 1, new UseEvent(placement)));
        Step(zone, startTick, 2);

        for (var i = 0; i < 4 && zone.World.Read<EventViews>(player).Prompt.IsOpen; i++)
        {
            var prompt = zone.World.Read<EventViews>(player).Prompt;
            zone.AddCommand(
                new PlayerCommand<AnswerEvent>(player, 1, new AnswerEvent(prompt.Step, AnswerEvent.Continue))
            );
            Step(zone, startTick + 2 + i, 2);
        }
    }

    private static DialogueQuestZone CreateZone(IGameDay? day = null)
    {
        var baseContent = DialogueQuestTestKit.NewContent();
        var map = baseContent.Maps.Items.Single(one => one.Definition.Id == CoreSystemTestKit.Map);
        var farMap = new MapContent(map.Definition with { Id = FarZoneMap, Zone = FarZone, Events = [] }, map.Chunks);

        // Placement GUIDs deliberately begin with digits ('0'..'9') to exercise dotted formula binding.
        var placedMap = new MapContent(
            map.Definition with
            {
                Events =
                [
                    new EventPlacement(
                        Guid.Parse("01000000-0000-4000-8000-000000000001"),
                        DailyChestId,
                        new TilePosition(2, 2)
                    ),
                    new EventPlacement(
                        Guid.Parse("11000000-0000-4000-8000-000000000002"),
                        SharedChestId,
                        new TilePosition(3, 2)
                    ),
                    new EventPlacement(
                        Guid.Parse("21000000-0000-4000-8000-000000000003"),
                        LockedChestId,
                        new TilePosition(4, 2)
                    ),
                    new EventPlacement(
                        Guid.Parse("31000000-0000-4000-8000-000000000004"),
                        PickupId,
                        new TilePosition(5, 2)
                    ),
                    new EventPlacement(
                        Guid.Parse("41000000-0000-4000-8000-000000000005"),
                        RestId,
                        new TilePosition(6, 2)
                    ),
                    new EventPlacement(
                        Guid.Parse("51000000-0000-4000-8000-000000000006"),
                        ShrineId,
                        new TilePosition(7, 2)
                    ),
                    new EventPlacement(
                        Guid.Parse("61000000-0000-4000-8000-000000000007"),
                        TeleporterId,
                        new TilePosition(8, 2)
                    ),
                    new EventPlacement(
                        Guid.Parse("71000000-0000-4000-8000-000000000008"),
                        MonsterGateId,
                        new TilePosition(9, 2)
                    ),
                    new EventPlacement(
                        Guid.Parse("81000000-0000-4000-8000-000000000009"),
                        LadderId,
                        new TilePosition(9, 4)
                    ),
                    new EventPlacement(
                        Guid.Parse("91000000-0000-4000-8000-00000000000a"),
                        HiddenPassageId,
                        new TilePosition(8, 4)
                    ),
                ],
            },
            map.Chunks
        );

        var events = new DefinitionCatalog<EventDefinition>([
            new EventDefinition
            {
                Id = DailyChestId,
                Name = new("event.daily.name"),
                Pages =
                [
                    new EventPage
                    {
                        Blocks = true,
                        Commands =
                        [
                            new EffectsCommand([
                                new GiveItemEffect(DialogueQuestTestKit.Gold, 5),
                                new SetVariableEffect("self.day", VariableScope.Character, VariableOperation.Set, 1)
                                {
                                    AmountFormula = "day",
                                },
                            ]),
                            new SayCommand(new("event.found")),
                        ],
                    },
                    new EventPage
                    {
                        Conditions = [new FormulaCondition("var.self.day == day")],
                        Blocks = true,
                        Commands = [new SayCommand(new("event.empty"))],
                    },
                ],
            },
            new EventDefinition
            {
                Id = SharedChestId,
                Name = new("event.shared.name"),
                Pages =
                [
                    new EventPage
                    {
                        Blocks = true,
                        Commands =
                        [
                            new EffectsCommand([
                                new GiveItemEffect(DialogueQuestTestKit.Gold, 15),
                                new SetVariableEffect("self.opened", VariableScope.World, VariableOperation.Set, 1),
                            ]),
                            new SayCommand(new("event.found")),
                        ],
                    },
                    new EventPage
                    {
                        Conditions = [new VariableCondition("self.opened", VariableScope.World)],
                        Blocks = true,
                        Commands = [new SayCommand(new("event.empty"))],
                    },
                ],
            },
            new EventDefinition
            {
                Id = LockedChestId,
                Name = new("event.locked_chest.name"),
                Pages =
                [
                    new EventPage { Blocks = true, Commands = [new SayCommand(new("event.locked"))] },
                    new EventPage
                    {
                        Conditions = [new HasItemCondition(DialogueQuestTestKit.Pelt)],
                        Blocks = true,
                        Commands =
                        [
                            new EffectsCommand([
                                new GiveItemEffect(DialogueQuestTestKit.Blade, 1),
                                new SetVariableEffect("self.opened", VariableScope.Character, VariableOperation.Set, 1),
                            ]),
                            new SayCommand(new("event.found")),
                        ],
                    },
                    new EventPage
                    {
                        Conditions = [new VariableCondition("self.opened")],
                        Blocks = true,
                        Commands = [new SayCommand(new("event.empty"))],
                    },
                ],
            },
            new EventDefinition
            {
                Id = PickupId,
                Name = new("event.pickup.name"),
                Pages =
                [
                    new EventPage
                    {
                        Trigger = EventTrigger.Enter,
                        Blocks = false,
                        Layer = EventLayer.Below,
                        Commands =
                        [
                            new EffectsCommand([
                                new GiveItemEffect(DialogueQuestTestKit.Pelt, 1),
                                new SetVariableEffect("self.ready", VariableScope.World, VariableOperation.Set, 1)
                                {
                                    AmountFormula = "tick + 2 * hertz",
                                },
                            ]),
                        ],
                    },
                    new EventPage
                    {
                        Conditions =
                        [
                            new FormulaCondition("world.self.ready > tick && world.self.ready <= tick + 2 * hertz"),
                        ],
                        Blocks = false,
                        Layer = EventLayer.Below,
                    },
                ],
            },
            new EventDefinition
            {
                Id = RestId,
                Name = new("event.rest.name"),
                Pages =
                [
                    new EventPage
                    {
                        Blocks = true,
                        Commands = [new EffectsCommand([new FullRestoreEffect()]), new SayCommand(new("event.rested"))],
                    },
                ],
            },
            new EventDefinition
            {
                Id = ShrineId,
                Name = new("event.shrine.name"),
                Pages =
                [
                    new EventPage
                    {
                        Blocks = true,
                        Commands =
                        [
                            new EffectsCommand([new SetRespawnEffect(CoreSystemTestKit.Map, new TilePosition(7, 2))]),
                            new SayCommand(new("event.bound")),
                        ],
                    },
                ],
            },
            new EventDefinition
            {
                Id = TeleporterId,
                Name = new("event.teleporter.name"),
                Pages =
                [
                    new EventPage
                    {
                        Trigger = EventTrigger.Enter,
                        Blocks = false,
                        Layer = EventLayer.Below,
                        Commands = [new EffectsCommand([new WarpEffect(FarZoneMap, new TilePosition(4, 5))])],
                    },
                ],
            },
            new EventDefinition
            {
                Id = MonsterGateId,
                Name = new("event.monster_gate.name"),
                Pages =
                [
                    new EventPage { Blocks = true, Commands = [new SayCommand(new("event.monsters_guard"))] },
                    new EventPage
                    {
                        Conditions = [new FormulaCondition("map.monsters == 0")],
                        Blocks = false,
                        Layer = EventLayer.Below,
                    },
                ],
            },
            new EventDefinition
            {
                Id = LadderId,
                Name = new("event.ladder.name"),
                Pages =
                [
                    new EventPage
                    {
                        Trigger = EventTrigger.Talk,
                        Blocks = true,
                        Commands =
                        [
                            new EffectsCommand([new WarpEffect(CoreSystemTestKit.Map, new TilePosition(2, 4))]),
                        ],
                    },
                ],
            },
            new EventDefinition
            {
                Id = HiddenPassageId,
                Name = new("event.passage.name"),
                Pages =
                [
                    new EventPage
                    {
                        Trigger = EventTrigger.Enter,
                        Blocks = false,
                        Layer = EventLayer.Above,
                        Commands =
                        [
                            new EffectsCommand([
                                new SetVariableEffect("self.found", VariableScope.Character, VariableOperation.Set, 1),
                            ]),
                        ],
                    },
                    new EventPage
                    {
                        Conditions = [new VariableCondition("self.found")],
                        Blocks = false,
                        Layer = EventLayer.Below,
                    },
                ],
            },
        ]);

        var content = new ContentSnapshot(
            baseContent.Revision,
            baseContent.SchemaVersion,
            baseContent.Definitions with
            {
                Events = events,
            },
            new MapCatalog([placedMap, farMap]),
            baseContent.Assets,
            baseContent.Rules with
            {
                Death = new DeathRules { RespawnSeconds = 1 },
            },
            baseContent.Localization
        );
        return new DialogueQuestZone(content, day: day);
    }

    private sealed class TestDay : IGameDay
    {
        public int Today { get; set; } = 1;
    }
}
