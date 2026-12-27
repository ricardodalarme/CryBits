using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Movement;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Server.Tests.Domain;
using CryBits.Gameplay.Server.Tests.Systems.Core;
using CryBits.Gameplay.Server.Tests.Systems.Inventory;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Shared.Ai;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Maps;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Simulation.Ecs;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Game;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Zones;

namespace CryBits.Gameplay.Server.Tests.Hosting;

/// <summary>Journal and durable side of a tick in one, like the server's ledger.</summary>
internal sealed class TestLedger : ITradeJournal, IZoneEffects
{
    internal bool Refuse { get; set; }

    internal bool FailPrepare { get; set; }

    internal List<TradeJournalEntry> Staged { get; } = [];

    internal List<TradeJournalEntry> Durable { get; } = [];

    public bool TryRecord(in TradeJournalEntry entry)
    {
        if (Refuse)
        {
            return false;
        }

        Staged.Add(entry);
        return true;
    }

    public void BeginZoneEffects(ZoneId zone) => Staged.Clear();

    public void PrepareZoneEffects()
    {
        if (FailPrepare)
        {
            throw new InvalidOperationException("refused at preflight");
        }
    }

    public void CommitZoneEffects()
    {
        Durable.AddRange(Staged);
        Staged.Clear();
    }

    public void DiscardZoneEffects() => Staged.Clear();
}

/// <summary>A layout of zones that run the built-in systems, without the server.</summary>
internal sealed class TestLayout(ContentSnapshot content, TestLedger ledger, params ZoneId[] zones) : IZoneLayout
{
    public PartyRegistry Parties { get; } = new(PartyRules.Default);

    public ContentSnapshot Content => content;

    public ZoneId Broken { get; init; }

    public IReadOnlyList<ZoneDefinition> Zones => [.. zones.Select(Define)];

    public ZoneDefinition Rebuild(ZoneDefinition definition, int restart) => Define(definition.Zone);

    public ZoneDefinition? CreateCopy(ZoneId zone, MapId map) => Define(zone, map);

    private ZoneDefinition Define(ZoneId id) => Define(id, default);

    private ZoneDefinition Define(ZoneId id, MapId copyOf)
    {
        var model = RpgServer.CreateDefaultGame().Server();
        var services = new ZoneServiceProvider(
            new TradeRegistry(TradeRules.Default, id, ledger), Parties, new RecordingSaveSink());
        return ZoneDefinition.Create(
            id,
            CoreSystemTestKit.WorldSeed,
            model.CreateDescriptors(services),
            pinned =>
            {
                if (id == Broken)
                {
                    throw new InvalidOperationException("broken on purpose");
                }

                var world = new World();
                model.RegisterComponents(world);
                return new ZoneState(id, world, pinned, new ZoneSpatialIndex(), CoreSystemTestKit.WorldSeed)
                {
                    CopyOf = copyOf,
                };
            });
    }
}

internal static class GameWorldTestKit
{
    internal static readonly TickRate Rate = new(30);

    internal static EntityHandle AddPlayer(
        ZoneState zone,
        int key,
        MapId map,
        TilePosition tile,
        InventoryState? bag = null)
    {
        var world = zone.World;
        var handle = world.Create(DomainTestKit.Key(key));
        var position = new Position(map, tile.ToWorldCenter(), Direction.Down);
        world.Add(handle, position);
        world.Add(handle, new MovementState(0, MovementMode.Walk, 140, Moving: false));
        world.Add(handle, new VitalPools(100, 50, 100, 50));
        world.Add(handle, new Appearance(default, 0, 0, 0, 0));
        world.Add(handle, new PlayerProfile(FixedString64.From("Hero"), InventoryTestKit.HeroClass, 0));
        world.Add(handle, new ProgressionState(0, 1, 0, 0, 0, 0, 0, 0));
        world.Add(handle, bag ?? InventoryState.Empty);
        world.Add(handle, EquipmentState.Empty);
        world.Add(handle, HotbarState.Empty);
        world.Add(handle, default(ShopSession));
        world.Add(handle, new AttackState(EntityHandle.None, 0, 0));
        world.Add(handle, new Aggro(EntityHandle.None, 0, 0));
        world.Add(handle, PathFollow.Empty);
        world.Add(handle, default(ZoneTransfer));
        zone.Spatial.Add(handle, position, collidable: false);
        return handle;
    }
}
