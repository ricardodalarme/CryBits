using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Contracts.Components;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Networking.Abstractions;
using CryBits.Server.Sessions;
using CryBits.Server.Interest;
using CryBits.Simulation.Snapshots;
using CryBits.Server.Ticking;
using CryBits.Server.World;
using CryBits.Server.Composition;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Variables;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Covers what only a running server can show about events: a warp effect that crosses zones, and a
/// pressure plate released by a player who leaves without stepping off it.
/// </summary>
public sealed class EventWarpAndPlateTests
{
    private const string Gate = "gate";

    private static readonly ZoneId SecondZone = new(Guid.Parse("12121212-1212-1212-1212-121212121212"));
    private static readonly MapId SecondMap = new(Guid.Parse("a2000000-0000-4000-8000-000000000001"));
    private static readonly TilePosition Spot = new(6, 6);
    private static readonly TilePosition Destination = new(2, 2);
    private static readonly ContentId<EventDefinition> EventId = new(Guid.Parse("e9000000-0000-4000-8000-000000000001"));

    [Fact]
    public async Task A_warp_effect_takes_a_player_to_a_map_of_another_zone()
    {
        await using var harness = NewHarness(Teleporter(), new VariableStore());
        harness.Tick();
        SessionActor actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);
        harness.Tick();
        EntityKey key = harness.Zone.World.Entities.Key(actor.SpawnHandle);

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
        SessionActor actor = await harness.CompleteHandshakeAsync(TestContext.Current.CancellationToken);
        harness.Tick();
        EntityHandle player = actor.SpawnHandle;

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

    private static long Switch(VariableStore variables) =>
        variables.GetNumber(VariableScope.World, Guid.Empty, Gate);

    private static void TickTimes(OnlineServerHarness harness, int ticks)
    {
        for (var index = 0; index < ticks; index++)
        {
            harness.Tick();
        }
    }

    private static void StepOnto(OnlineServerHarness harness, EntityHandle player)
    {
        Position before = harness.Zone.World.Read<Position>(player);
        Position to = before with { World = Spot.ToWorldCenter() };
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

    private static OnlineServerHarness NewHarness(EventDefinition definition, VariableStore variables)
    {
        ContentSnapshot basic = OnlineServerHarness.BuildContent();
        MapContent source = basic.Maps.Get(TestData.Map);
        var village = new MapContent(
            source.Definition with
            {
                Events = [new EventPlacement(Guid.Parse("91000000-0000-4000-8000-000000000001"), definition.Id, Spot)],
            },
            source.Chunks);
        var wilds = new MapContent(
            source.Definition with { Id = SecondMap, Zone = SecondZone, Events = [] },
            source.Chunks);
        var content = new ContentSnapshot(
            basic.Revision,
            basic.SchemaVersion,
            basic.Definitions with { Events = new DefinitionCatalog<EventDefinition>([definition]) },
            new MapCatalog([village, wilds]),
            basic.Assets,
            basic.Rules,
            basic.Localization);
        // The engine's own system graph, so the events run as they do on a real server.
        return new OnlineServerHarness(
            contentSnapshot: content,
            withSecondZone: true,
            layout: new ProductionServerZoneLayout([TestData.Zone, SecondZone], new AcceptingSink(), variables: variables));
    }

    private sealed class AcceptingSink : ICharacterSnapshotSink
    {
        public bool TryEnqueue(in CharacterSnapshot snapshot) => true;
    }

    private static EventDefinition Teleporter() => new()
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

    private static EventDefinition PressurePlate()
    {
        var isOn = new VariableCondition(Gate, VariableScope.World);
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
                        new EffectsCommand([new SetVariableEffect(Gate, VariableScope.World, VariableOperation.Set, 1)]),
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
                        new EffectsCommand([new SetVariableEffect(Gate, VariableScope.World, VariableOperation.Set, 0)]),
                    ],
                },
            ],
        };
    }
}
