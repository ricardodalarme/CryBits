using System.Globalization;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.GroundItems;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Trade;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Testing.Scenarios;

/// <summary>
/// Builds a <see cref="HarnessScenario"/> with a fluent, deterministic scheduling DSL.
/// </summary>
/// <remarks>
/// <para>
/// Spawns registered on the builder happen at the scenario start tick. Actions registered through
/// <see cref="At(long)"/> happen at the tick they name, in declaration order within that tick. Every command
/// the builder creates consumes one monotonic sequence number, so the command stream is reproducible and does
/// not depend on when a test built it.
/// </para>
/// <para>
/// The builder rejects a duplicate spawn key or a duplicate collidable spawn tile immediately: those are
/// scenario authoring mistakes, not simulation outcomes, and a clear build-time error beats a failed tick.
/// </para>
/// </remarks>
public sealed class HarnessScenarioBuilder
{
    private readonly ContentSnapshot _content;
    private readonly ulong _worldSeed;
    private readonly ZoneId _zone;
    private readonly List<ScenarioAction> _actions = [];
    private readonly HashSet<EntityKey> _keys = [];
    private readonly HashSet<(MapId Map, TilePosition Tile)> _occupiedTiles = [];

    private MapId _map;
    private TickRate _rate = TickRate.Default;
    private Tick _startTick = Tick.Zero;
    private int _tickCount = 60;
    private int _groundItemDespawnTicks = GroundItemSystem.DefaultDespawnTicks;
    private ulong _partyIdSeed = PartyRegistry.DefaultIdSeed;
    private ulong _tradeIdSeed = TradeRegistry.DefaultIdSeed;
    private uint _nextSequence = 1;

    /// <summary>Initializes a builder for a content snapshot, seed, zone, and default map.</summary>
    /// <param name="content">The fixture content snapshot.</param>
    /// <param name="worldSeed">The world seed of the run.</param>
    /// <param name="zone">The simulated zone.</param>
    /// <param name="map">The default map of scenario spawns.</param>
    /// <exception cref="ArgumentNullException"><paramref name="content"/> is <see langword="null"/>.</exception>
    public HarnessScenarioBuilder(ContentSnapshot content, ulong worldSeed, ZoneId zone, MapId map)
    {
        ArgumentNullException.ThrowIfNull(content);

        _content = content;
        _worldSeed = worldSeed;
        _zone = zone;
        _map = map;
    }

    /// <summary>Sets the default map of scenario spawns.</summary>
    /// <param name="map">The map identity.</param>
    /// <returns>This builder.</returns>
    public HarnessScenarioBuilder WithMap(MapId map)
    {
        _map = map;
        return this;
    }

    /// <summary>Sets the fixed tick rate.</summary>
    /// <param name="hertz">The ticks per second, from 1 to 1000.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="hertz"/> is outside the supported range.</exception>
    public HarnessScenarioBuilder WithTickRate(int hertz)
    {
        _rate = new TickRate(hertz);
        return this;
    }

    /// <summary>Sets the first simulated tick.</summary>
    /// <param name="tick">The start tick. Must be non-negative.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tick"/> is negative.</exception>
    public HarnessScenarioBuilder WithStartTick(Tick tick)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tick.Value);
        _startTick = tick;
        return this;
    }

    /// <summary>Sets the number of ticks a full run simulates.</summary>
    /// <param name="ticks">The tick count. Must be positive.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ticks"/> is not positive.</exception>
    public HarnessScenarioBuilder WithTicks(int ticks)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ticks);
        _tickCount = ticks;
        return this;
    }

    /// <summary>Sets the ground-stack lifetime.</summary>
    /// <param name="ticks">The lifetime in ticks, or zero when stacks never expire. Must not be negative.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ticks"/> is negative.</exception>
    public HarnessScenarioBuilder WithGroundItemDespawnTicks(int ticks)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ticks);
        _groundItemDespawnTicks = ticks;
        return this;
    }

    /// <summary>Sets the first party identity value of the run.</summary>
    /// <param name="seed">The identity seed. Zero means <see cref="PartyRegistry.DefaultIdSeed"/>.</param>
    /// <returns>This builder.</returns>
    /// <remarks>
    /// The seed changes the party identity a run allocates, which the state hash covers. Zero is normalized to
    /// the default, so a scenario spelled with zero and one produces the same record and the same hashes.
    /// </remarks>
    public HarnessScenarioBuilder WithPartyIdSeed(ulong seed)
    {
        _partyIdSeed = seed == 0 ? PartyRegistry.DefaultIdSeed : seed;
        return this;
    }

    /// <summary>Sets the first trade identity value of the run.</summary>
    /// <param name="seed">The identity seed. Zero means <see cref="TradeRegistry.DefaultIdSeed"/>.</param>
    /// <returns>This builder.</returns>
    /// <remarks>
    /// The seed changes the trade identity a run allocates, which the state hash covers. Zero is normalized to
    /// the default, so a scenario spelled with zero and one produces the same record and the same hashes.
    /// </remarks>
    public HarnessScenarioBuilder WithTradeIdSeed(ulong seed)
    {
        _tradeIdSeed = seed == 0 ? TradeRegistry.DefaultIdSeed : seed;
        return this;
    }

    /// <summary>Spawns a player at the scenario start tick.</summary>
    /// <param name="key">The durable identity of the player.</param>
    /// <param name="tile">The starting tile.</param>
    /// <param name="name">The character name.</param>
    /// <param name="heroClass">The class definition the character follows.</param>
    /// <param name="inventory">The starting inventory, or <see langword="null"/> for empty.</param>
    /// <param name="equipment">The starting equipment, or <see langword="null"/> for empty.</param>
    /// <param name="hotbar">The starting hotbar, or <see langword="null"/> for empty.</param>
    /// <param name="hp">The starting hit points.</param>
    /// <param name="mp">The starting magic points.</param>
    /// <param name="maxHp">The maximum hit points.</param>
    /// <param name="maxMp">The maximum magic points.</param>
    /// <param name="experience">The starting experience total.</param>
    /// <param name="level">The starting level.</param>
    /// <returns>This builder.</returns>
    public HarnessScenarioBuilder Player(
        EntityKey key,
        TilePosition tile,
        string name,
        ContentId<ClassDefinition> heroClass,
        InventoryState? inventory = null,
        EquipmentState? equipment = null,
        HotbarState? hotbar = null,
        int hp = 100,
        int mp = 50,
        int maxHp = 100,
        int maxMp = 50,
        long experience = 0,
        int level = 1
    ) =>
        Player(
            new PlayerSpawn(
                key,
                _map,
                tile,
                name,
                heroClass,
                inventory ?? InventoryState.Empty,
                equipment ?? EquipmentState.Empty,
                hotbar ?? HotbarState.Empty,
                hp,
                mp,
                maxHp,
                maxMp,
                experience,
                level
            )
        );

    /// <summary>Spawns a player at the scenario start tick from a full spawn record.</summary>
    /// <param name="spawn">The spawn record.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="spawn"/> is <see langword="null"/>.</exception>
    public HarnessScenarioBuilder Player(PlayerSpawn spawn)
    {
        ArgumentNullException.ThrowIfNull(spawn);

        RegisterKey(spawn.Key);
        RegisterTile(spawn.Map, spawn.Tile);
        return Add(new SpawnPlayerAction(_startTick, spawn));
    }

    /// <summary>Spawns a non-player character at the scenario start tick.</summary>
    /// <param name="key">The durable identity of the NPC.</param>
    /// <param name="tile">The starting tile.</param>
    /// <param name="definition">The NPC definition.</param>
    /// <param name="hp">The starting hit points.</param>
    /// <param name="maxHp">The maximum hit points, or a negative value to use <paramref name="hp"/>.</param>
    /// <param name="respawnSeconds">The authored respawn delay, in seconds.</param>
    /// <returns>This builder.</returns>
    public HarnessScenarioBuilder Npc(
        EntityKey key,
        TilePosition tile,
        ContentId<NpcDefinition> definition,
        int hp,
        int maxHp = -1,
        int respawnSeconds = 1
    ) => Npc(new NpcSpawn(key, _map, tile, definition, hp, maxHp < 0 ? hp : maxHp, respawnSeconds));

    /// <summary>Spawns a non-player character at the scenario start tick from a full spawn record.</summary>
    /// <param name="spawn">The spawn record.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="spawn"/> is <see langword="null"/>.</exception>
    public HarnessScenarioBuilder Npc(NpcSpawn spawn)
    {
        ArgumentNullException.ThrowIfNull(spawn);

        RegisterKey(spawn.Key);
        RegisterTile(spawn.Map, spawn.Tile);
        return Add(new SpawnNpcAction(_startTick, spawn));
    }

    /// <summary>Places a ground stack at the scenario start tick.</summary>
    /// <param name="key">The durable identity of the ground-item entity.</param>
    /// <param name="tile">The tile the stack lies on.</param>
    /// <param name="item">The item definition.</param>
    /// <param name="amount">The stack size; must be positive.</param>
    /// <param name="despawnTick">The inclusive expiry tick, or zero for no expiry.</param>
    /// <returns>This builder.</returns>
    public HarnessScenarioBuilder GroundItem(
        EntityKey key,
        TilePosition tile,
        ContentId<ItemDefinition> item,
        int amount,
        long despawnTick = 0
    ) => GroundItem(new GroundItemSpawn(key, _map, tile, item, amount, despawnTick));

    /// <summary>Places a ground stack at the scenario start tick from a full spawn record.</summary>
    /// <param name="spawn">The spawn record.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="spawn"/> is <see langword="null"/>.</exception>
    public HarnessScenarioBuilder GroundItem(GroundItemSpawn spawn)
    {
        ArgumentNullException.ThrowIfNull(spawn);

        RegisterKey(spawn.Key);
        return Add(new SpawnGroundItemAction(_startTick, spawn));
    }

    /// <summary>Starts scheduling actions at a tick.</summary>
    /// <param name="tick">The tick number.</param>
    /// <returns>A builder for the actions of that tick.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="tick"/> is negative.</exception>
    public ScenarioTick At(long tick)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tick);
        return new ScenarioTick(this, new Tick(tick));
    }

    /// <summary>Starts scheduling actions at a tick.</summary>
    /// <param name="tick">The tick.</param>
    /// <returns>A builder for the actions of that tick.</returns>
    public ScenarioTick At(Tick tick) => new(this, tick);

    /// <summary>Builds the immutable scenario.</summary>
    /// <returns>The scenario.</returns>
    /// <exception cref="ArgumentException">The configuration or a scheduled action is invalid.</exception>
    public HarnessScenario Build()
    {
        if (_tickCount <= 0)
        {
            throw new ArgumentException("A scenario must simulate at least one tick.", nameof(_tickCount));
        }

        if (_map.IsEmpty)
        {
            throw new ArgumentException("A scenario must name the map its spawns use.", nameof(_map));
        }

        return new HarnessScenario(
            _content,
            _worldSeed,
            _zone,
            _map,
            _rate,
            _startTick,
            _tickCount,
            _groundItemDespawnTicks,
            _partyIdSeed,
            _tradeIdSeed,
            [.. _actions]
        );
    }

    /// <summary>Takes the next monotonic command sequence number.</summary>
    /// <returns>The sequence number.</returns>
    internal uint NextSequence() => _nextSequence++;

    /// <summary>Appends an action at its tick, keeping the schedule sorted and declaration-stable.</summary>
    /// <param name="action">The action to append.</param>
    /// <returns>This builder.</returns>
    internal HarnessScenarioBuilder Add(ScenarioAction action)
    {
        ArgumentNullException.ThrowIfNull(action);

        var index = _actions.Count;
        while (index > 0 && _actions[index - 1].Tick.Value > action.Tick.Value)
        {
            index--;
        }

        _actions.Insert(index, action);
        return this;
    }

    /// <summary>Registers a spawn key and rejects a duplicate before the run starts.</summary>
    /// <param name="key">The spawn key.</param>
    /// <exception cref="ArgumentException">The key is empty or already scheduled.</exception>
    internal void RegisterKey(EntityKey key)
    {
        if (key.IsEmpty)
        {
            throw new ArgumentException("A scenario spawn key must not be empty.", nameof(key));
        }

        if (!_keys.Add(key))
        {
            throw new ArgumentException(
                $"The scenario already schedules a spawn with the key {key}; entity keys must be unique.",
                nameof(key)
            );
        }
    }

    /// <summary>Registers a collidable spawn tile and rejects a duplicate before the run starts.</summary>
    /// <param name="map">The map of the spawn.</param>
    /// <param name="tile">The spawn tile.</param>
    /// <exception cref="ArgumentException">Another collidable spawn already occupies the tile.</exception>
    internal void RegisterTile(MapId map, TilePosition tile)
    {
        if (!_occupiedTiles.Add((map, tile)))
        {
            throw new ArgumentException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The scenario already spawns a collidable entity at map {map.Value} tile {tile.X},{tile.Y}; two collidable entities cannot share a tile."
                ),
                nameof(tile)
            );
        }
    }
}
