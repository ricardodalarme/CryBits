using CryBits.Content.Maps;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Maps;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Tests.Domain;
using CryBits.Gameplay.Server.Tests.Systems.Core;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Simulation.Game;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Tests.Hosting;

/// <summary>Zone transfers and map copies of a game world run without the server.</summary>
public sealed class ZoneTravelTests
{
    private static readonly ZoneId First = CoreSystemTestKit.Zone;
    private static readonly ZoneId Second = new(Guid.Parse("b2b2b2b2-0000-4000-8000-000000000002"));
    private static readonly TilePosition Door = new(2, 1);
    private static readonly TilePosition Arrival = new(3, 3);

    private sealed record Setup(
        GameWorld Game,
        TestLayout Layout,
        MapCopyDirectory Copies,
        ZoneTransit Transit,
        ZoneState Source,
        EntityHandle Player
    );

    private static Setup Create()
    {
        var content = CoreSystemTestKit.NewContent(
            includeWarpMap: true,
            warps: [new WarpEdge(Door, new WarpTarget(CoreSystemTestKit.WarpMap, Arrival, Direction.Up))],
            warpMapZone: Second
        );
        var layout = new TestLayout(content, new TestLedger(), First, Second);
        var game = new GameWorld(layout, GameWorldTestKit.Rate);
        Assert.True(game.Build(content));
        ZoneState? Find(ZoneId id) => game.TryGet(id, out var found) ? found.Zone : null;
        var copies = new MapCopyDirectory(
            game,
            layout,
            Find,
            new PartyMapCopyGroups(layout.Parties),
            GameWorldTestKit.Rate,
            maxCopies: 2
        );
        var transit = new ZoneTransit(new ZoneTravelRules(GameWorldTestKit.Rate), copies, Find);
        var source = Find(First)!;
        var player = GameWorldTestKit.AddPlayer(source, 1, CoreSystemTestKit.Map, Door);
        return new Setup(game, layout, copies, transit, source, player);
    }

    private static void Ask(Setup setup, TilePosition tile)
    {
        using var write = setup.Source.World.Write<ZoneTransfer>(setup.Player);
        write.Value = new ZoneTransfer(Second, CoreSystemTestKit.WarpMap, tile, TransferState.Requested);
    }

    private static TravelResult Travel(Setup setup) =>
        setup.Transit.Travel(setup.Source, setup.Player, DomainTestKit.Key(1), setup.Layout.Content, new Tick(5));

    [Fact]
    public void A_warp_carries_the_whole_entity_to_the_other_zone()
    {
        var setup = Create();
        Ask(setup, Arrival);

        var result = Travel(setup);

        Assert.Equal(TravelStatus.Moved, result.Status);
        Assert.False(setup.Source.World.Entities.IsAlive(setup.Player));
        Assert.Equal(0, setup.Source.Spatial.Count);
        var target = result.Target!;
        Assert.Equal(Second, target.Id);
        Assert.Equal(1, target.Spatial.Count);
        Assert.Equal(DomainTestKit.Key(1), target.World.Entities.Key(result.Handle));
        Assert.Equal(
            (CoreSystemTestKit.WarpMap, Arrival, Direction.Up),
            (
                target.World.Read<Position>(result.Handle).Map,
                target.World.Read<Position>(result.Handle).Tile,
                target.World.Read<Position>(result.Handle).Facing
            )
        );
        Assert.False(target.World.Read<ZoneTransfer>(result.Handle).HasTarget);
    }

    [Fact]
    public void What_belonged_to_the_old_place_does_not_travel()
    {
        var setup = Create();
        Ask(setup, Arrival);
        var source = setup.Source.World;
        var casting = Casting
            .Empty.Begin(new(Guid.NewGuid()), setup.Player, 1, 90, 0, 0)
            .WithProjectile(
                0,
                new Projectile(Guid.NewGuid(), setup.Player, 1, 1, 1, 0, 10, 1, 0, setup.Player, CoreSystemTestKit.Map)
            );
        source.Add(setup.Player, casting);
        source.Add(setup.Player, new DialogueSession(setup.Player, new(Guid.NewGuid()), 2));
        source.Add(setup.Player, new MapAreaContact(7));
        using (var write = source.Write<AttackState>(setup.Player))
        {
            write.Value = new AttackState(setup.Player, 3, 10, FightUntilTick: 400);
        }

        var result = Travel(setup);

        var world = result.Target!.World;
        Assert.Equal(Casting.Empty, world.Read<Casting>(result.Handle));
        Assert.Equal(EntityHandle.None, world.Read<DialogueSession>(result.Handle).Speaker);
        Assert.Equal(2, world.Read<DialogueSession>(result.Handle).Node);
        Assert.Equal(0, world.Read<MapAreaContact>(result.Handle).AreaId);
        Assert.False(world.Read<AttackState>(result.Handle).HasTarget);
        Assert.Equal(400, world.Read<AttackState>(result.Handle).FightUntilTick);
    }

    [Fact]
    public void A_request_no_warp_leads_to_is_dropped_and_the_entity_stays()
    {
        var setup = Create();
        Ask(setup, new TilePosition(6, 6));

        var result = Travel(setup);

        Assert.Equal(TravelStatus.Refused, result.Status);
        Assert.True(setup.Source.World.Entities.IsAlive(setup.Player));
        Assert.False(setup.Source.World.Read<ZoneTransfer>(setup.Player).HasTarget);
        Assert.True(setup.Game.TryGet(Second, out var other));
        Assert.Equal(0, other.Zone.World.Entities.AliveCount);
    }

    [Fact]
    public void A_party_shares_a_map_copy_until_it_stays_empty()
    {
        var setup = Create();
        var content = setup.Layout.Content;
        Assert.True(content.Maps.TryGet(CoreSystemTestKit.WarpMap, out var authored));
        var map = authored.Definition with { Copy = new MapCopyRule(MapCopies.Party, ResetSeconds: 1) };
        var (first, second, stranger) = (DomainTestKit.Key(1), DomainTestKit.Key(2), DomainTestKit.Key(3));
        Assert.True(setup.Layout.Parties.Restore(new(1), first, [first, second]));

        var copy = setup.Copies.FindOrOpen(content, map, first, out var opened)!;
        Assert.True(opened);
        Assert.Same(copy, setup.Copies.FindOrOpen(content, map, second, out var reopened));
        Assert.False(reopened);
        Assert.NotSame(copy, setup.Copies.FindOrOpen(content, map, stranger, out _));
        Assert.Null(setup.Copies.FindOrOpen(content, map, DomainTestKit.Key(4), out _));
        Assert.True(setup.Copies.HasLeft(copy.Id, stranger));
        Assert.False(setup.Copies.HasLeft(copy.Id, second));

        Assert.Empty(setup.Copies.CloseEmpty(new Tick(10), _ => false));
        var closed = setup.Copies.CloseEmpty(new Tick(40), zone => zone != copy.Id);

        Assert.Equal((copy.Id, CoreSystemTestKit.WarpMap), Assert.Single(closed));
        Assert.False(setup.Game.TryGet(copy.Id, out _));
        Assert.Equal(1, setup.Copies.Count);
    }

    [Fact]
    public void A_copy_that_faulted_is_forgotten()
    {
        var setup = Create();
        var content = setup.Layout.Content;
        Assert.True(content.Maps.TryGet(CoreSystemTestKit.WarpMap, out var authored));
        var map = authored.Definition with { Copy = new MapCopyRule(MapCopies.Party) };
        var key = DomainTestKit.Key(1);
        var copy = setup.Copies.FindOrOpen(content, map, key, out _)!;

        _ = setup.Game.Restart(copy.Id, new Tick(2), content, out _);
        var next = setup.Copies.FindOrOpen(content, map, key, out var opened);

        Assert.True(opened);
        Assert.NotEqual(copy.Id, next!.Id);
        Assert.Equal(1, setup.Copies.Count);
    }
}
