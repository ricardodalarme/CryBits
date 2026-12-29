using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Maps;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Server.Saving;
using CryBits.Gameplay.Server.Variables;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Server.Sessions;
using CryBits.Server.Setup;
using CryBits.Server.Tests.Setup;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Covers what only a running server can show about events: a warp effect that crosses zones, and a
/// pressure plate released by a player who leaves without stepping off it.
/// </summary>
public sealed class EventWarpAndPlateTests
{
    private const string Gate = "gate";
    private const string SelfSwitch = "self.down";
    private const string Collapsed = "collapsed";

    private static readonly Guid PlatePlacement = Guid.Parse("91000000-0000-4000-8000-000000000001");
    private static readonly Guid OtherPlacement = Guid.Parse("91000000-0000-4000-8000-000000000002");
    private static readonly ZoneId SecondZone = new(Guid.Parse("12121212-1212-1212-1212-121212121212"));
    private static readonly MapId SecondMap = new(Guid.Parse("a2000000-0000-4000-8000-000000000001"));
    private static readonly TilePosition Spot = new(6, 6);
    private static readonly TilePosition OtherSpot = new(7, 6);
    private static readonly TilePosition OffSpot = new(5, 6);
    private static readonly TilePosition Destination = new(2, 2);
    private static readonly ContentId<EventDefinition> EventId = new(
        Guid.Parse("e9000000-0000-4000-8000-000000000001")
    );
    private static readonly ContentId<EventDefinition> OtherEventId = new(
        Guid.Parse("e9000000-0000-4000-8000-000000000002")
    );

    [Fact]
    public async Task A_warp_effect_takes_a_player_to_a_map_of_another_zone()
    {
        await using var harness = NewHarness(Teleporter(), new VariableStore());
        harness.Tick();
        var actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);
        harness.Tick();
        var key = harness.Zone.World.Entities.Key(actor.SpawnHandle);

        StepOnto(harness, actor.SpawnHandle);
        TickTimes(harness, 6);

        Assert.Equal(SecondZone, actor.Observer.Zone);
        var position = harness.SecondZone!.World.Read<Position>(Find(harness.SecondZone, key));
        Assert.Equal(SecondMap, position.Map);
        Assert.Equal(Destination, position.Tile);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_pressure_plate_is_released_by_a_player_who_disconnects_or_is_warped_off(bool disconnect)
    {
        var variables = new VariableStore();
        await using var harness = NewHarness(PressurePlate(), variables);
        harness.Tick();
        var actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);
        harness.Tick();
        var player = actor.SpawnHandle;

        StepOnto(harness, player);
        TickTimes(harness, 4);
        Assert.Equal(1, Switch(variables));

        if (disconnect)
        {
            actor.RequestAbort(SessionCloseReason.ClientRequest);
        }
        else
        {
            using var write = harness.Zone.World.Write<ZoneTransfer>(player);
            write.Value = new ZoneTransfer(SecondZone, SecondMap, Destination, TransferState.Committed);
        }

        TickTimes(harness, 4);
        Assert.Equal(0, Switch(variables));
    }

    [Fact]
    public async Task A_switch_a_pressure_plate_left_on_is_released_when_the_map_is_entered_again()
    {
        var variables = new VariableStore();
        _ = variables.SetNumber(VariableScope.World, Guid.Empty, Gate, 1);
        await using var harness = NewHarness(PressurePlate(), variables);
        harness.Tick();
        _ = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);

        TickTimes(harness, 4);

        Assert.Equal(0, Switch(variables));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_pressure_plate_with_a_self_switch_releases_on_step_off_and_disconnect(bool disconnect)
    {
        var variables = new VariableStore();
        var boundKey = $"e.{PlatePlacement:N}.down";
        await using var harness = NewHarness(PressurePlate(SelfSwitch), variables);
        harness.Tick();
        var actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);
        harness.Tick();
        var player = actor.SpawnHandle;

        StepOnto(harness, player, Spot);
        TickTimes(harness, 4);
        Assert.Equal(1, variables.GetNumber(VariableScope.World, Guid.Empty, boundKey));

        if (disconnect)
        {
            actor.RequestAbort(SessionCloseReason.ClientRequest);
        }
        else
        {
            StepOnto(harness, player, OffSpot);
        }

        TickTimes(harness, 4);
        Assert.Equal(0, variables.GetNumber(VariableScope.World, Guid.Empty, boundKey));
    }

    [Fact]
    public async Task A_leave_only_event_and_a_lever_sharing_a_plate_switch_are_not_touched_on_map_entry()
    {
        var variables = new VariableStore();
        _ = variables.SetNumber(VariableScope.World, Guid.Empty, Gate, 1);
        await using var harness = NewHarness(
            [PressurePlate(), CollapsingBridge(), Lever()],
            [
                new EventPlacement(PlatePlacement, EventId, Spot),
                new EventPlacement(OtherPlacement, OtherEventId, OtherSpot),
            ],
            variables
        );
        harness.Tick();
        var actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);
        harness.Tick();
        TickTimes(harness, 4);

        // Neither the Leave-only bridge nor the lever's switch was altered just because a player entered.
        Assert.Equal(0, variables.GetNumber(VariableScope.World, Guid.Empty, Collapsed));
        Assert.Equal(1, Switch(variables));

        // Walking onto and off the Leave-only bridge still triggers its Leave page normally.
        StepOnto(harness, actor.SpawnHandle, OtherSpot);
        TickTimes(harness, 4);
        StepOnto(harness, actor.SpawnHandle, OffSpot);
        TickTimes(harness, 4);
        Assert.Equal(1, variables.GetNumber(VariableScope.World, Guid.Empty, Collapsed));
    }

    private static long Switch(VariableStore variables) => variables.GetNumber(VariableScope.World, Guid.Empty, Gate);

    private static void TickTimes(OnlineServerHarness harness, int ticks)
    {
        for (var index = 0; index < ticks; index++)
        {
            harness.Tick();
        }
    }

    private static void StepOnto(OnlineServerHarness harness, EntityHandle player, TilePosition? tile = null)
    {
        var before = harness.Zone.World.Read<Position>(player);
        var to = before with { World = (tile ?? Spot).ToWorldCenter() };
        harness.Zone.Spatial.Move(player, before, to, collidable: false);
        using var write = harness.Zone.World.Write<Position>(player);
        write.Value = to;
    }

    private static EntityHandle Find(ZoneState zone, EntityKey key)
    {
        foreach (var handle in zone.World.Entities.Alive())
        {
            if (zone.World.Entities.Key(handle).Equals(key))
            {
                return handle;
            }
        }

        return EntityHandle.None;
    }

    private static OnlineServerHarness NewHarness(EventDefinition definition, VariableStore variables) =>
        NewHarness([definition], [new EventPlacement(PlatePlacement, definition.Id, Spot)], variables);

    private static OnlineServerHarness NewHarness(
        ImmutableArray<EventDefinition> definitions,
        ImmutableArray<EventPlacement> placements,
        VariableStore variables
    )
    {
        var basic = OnlineServerHarness.BuildContent();
        var source = basic.Maps.Get(TestData.Map);
        var village = new MapContent(source.Definition with { Events = placements }, source.Chunks);
        var wilds = new MapContent(
            source.Definition with
            {
                Id = SecondMap,
                Zone = SecondZone,
                Events = [],
            },
            source.Chunks
        );
        var content = new ContentSnapshot(
            basic.Revision,
            basic.SchemaVersion,
            basic.Definitions with
            {
                Events = new DefinitionCatalog<EventDefinition>(definitions),
            },
            new MapCatalog([village, wilds]),
            basic.Assets,
            basic.Rules,
            basic.Localization
        );
        // The engine's own system graph, so the events run as they do on a real server.
        return new OnlineServerHarness(
            contentSnapshot: content,
            withSecondZone: true,
            layout: new ProductionServerZoneLayout(
                [TestData.Zone, SecondZone],
                new AcceptingSink(),
                new BoundedTradeJournal(),
                variables: variables,
                itemCustody: new AcceptingItemCustody()
            )
        );
    }

    private sealed class AcceptingSink : ICharacterSaveSink
    {
        public bool TryEnqueue(in CharacterSave snapshot) => true;
    }

    private static EventDefinition Teleporter() =>
        new()
        {
            Id = EventId,
            Name = new("event.teleporter.name"),
            Pages =
            [
                new EventPage
                {
                    Trigger = EventTrigger.Enter,
                    Blocks = false,
                    Layer = EventLayer.Below,
                    Commands = [new EffectsCommand([new WarpEffect(SecondMap, Destination)])],
                },
            ],
        };

    private static EventDefinition PressurePlate(string key = Gate)
    {
        var isOn = new VariableCondition(key, VariableScope.World);
        return new()
        {
            Id = EventId,
            Name = new("event.plate.name"),
            Pages =
            [
                new EventPage
                {
                    Trigger = EventTrigger.Enter,
                    Blocks = false,
                    Layer = EventLayer.Below,
                    Commands =
                    [
                        new EffectsCommand([new SetVariableEffect(key, VariableScope.World, VariableOperation.Set, 1)]),
                    ],
                },
                new EventPage
                {
                    Conditions = [isOn],
                    Trigger = EventTrigger.Leave,
                    Blocks = false,
                    Layer = EventLayer.Below,
                    Commands =
                    [
                        new EffectsCommand([new SetVariableEffect(key, VariableScope.World, VariableOperation.Set, 0)]),
                    ],
                },
            ],
        };
    }

    private static EventDefinition CollapsingBridge() =>
        new()
        {
            Id = OtherEventId,
            Name = new("event.bridge.name"),
            Pages =
            [
                new EventPage
                {
                    Trigger = EventTrigger.Leave,
                    Blocks = false,
                    Layer = EventLayer.Below,
                    Commands =
                    [
                        new EffectsCommand([
                            new SetVariableEffect(Collapsed, VariableScope.World, VariableOperation.Set, 1),
                        ]),
                    ],
                },
            ],
        };

    private static EventDefinition Lever() =>
        new()
        {
            Id = new ContentId<EventDefinition>(Guid.Parse("e9000000-0000-4000-8000-000000000003")),
            Name = new("event.lever.name"),
            Pages =
            [
                new EventPage
                {
                    Blocks = true,
                    Commands =
                    [
                        new EffectsCommand([
                            new SetVariableEffect(Gate, VariableScope.World, VariableOperation.Set, 1),
                        ]),
                    ],
                },
            ],
        };
}
