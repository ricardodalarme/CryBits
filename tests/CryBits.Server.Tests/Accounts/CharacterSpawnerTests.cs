using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Contracts.Components;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Quests;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Persistence.Models;
using CryBits.Server.Accounts;
using CryBits.Server.Tests.Integration;
using CryBits.Server.Tests.Replication;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Zones;
using Microsoft.Extensions.Logging;
using Mining.Server;
using Mining.Shared;
using System.Collections.Immutable;

namespace CryBits.Server.Tests.Accounts;

/// <summary>
/// Covers the character spawn producer's placement fallback, required component set, spatial index, and
/// explicit failure when the content does not describe the character class.
/// </summary>
public sealed class CharacterSpawnerTests
{
    private static readonly ZoneId OtherZone = new(Guid.Parse("d1000000-0000-4000-8000-000000000001"));
    private static readonly MapId OtherMap = new(Guid.Parse("d1000000-0000-4000-8000-000000000002"));
    private static readonly ContentId<ClassDefinition> MissingClass = new(Guid.Parse("d1000000-0000-4000-8000-000000000003"));

    private static readonly Guid LeaderId = Guid.Parse("d1000000-0000-4000-8000-000000000005");
    private static readonly Guid MemberId = Guid.Parse("d1000000-0000-4000-8000-000000000006");

    [Fact]
    public void Spawn_restores_a_save_at_the_same_world_position()
    {
        var content = OnlineServerHarness.BuildContent();
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        var record = TestData.Character("Alice", characterId: Guid.Parse("d2000000-0000-4000-8000-0000000000ad"));
        var world = new WorldPosition((2 * WorldUnits.PerTile) + 500, (2 * WorldUnits.PerTile) + 500);
        var saved = record.State with
        {
            World = world,
        };
        var loaded = CryBits.Persistence.EntityFrameworkCore.Json.CharacterStateJson.TryDeserialize(
            CryBits.Persistence.EntityFrameworkCore.Json.CharacterStateJson.Serialize(saved));
        Assert.True(loaded.IsSuccess);
        record = record.WithState(
            loaded.Value,
            record.ContentRevision,
            record.UpdatedAt,
            record.LastSeenAt);
        var spawner = new CharacterSpawner();

        var result = spawner.Spawn(zone, content, SpawnRequest(record));

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : string.Empty);
        Assert.Equal(world, zone.World.Read<Position>(result.Value).World);
    }

    [Fact]
    public void Spawn_reports_a_saved_vital_the_content_no_longer_defines()
    {
        var content = OnlineServerHarness.BuildContent();
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        var record = TestData.Character("Alice", characterId: Guid.Parse("d2000000-0000-4000-8000-0000000000ae"));
        record = record.WithState(
            record.State.With(new CryBits.Persistence.Models.ModuleSaveSection(
                "rpg.custom_vitals", 1, "{\"current\":{\"sanity\":3}}")),
            record.ContentRevision,
            record.UpdatedAt,
            record.LastSeenAt);
        var logger = new MessageLogger();

        var result = new CharacterSpawner(logger: logger).Spawn(zone, content, SpawnRequest(record));

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : string.Empty);
        Assert.Contains(logger.Messages, message => message.Contains("'sanity'", StringComparison.Ordinal));
    }

    [Fact]
    public void Spawn_restores_spells_their_cooldowns_and_a_spell_on_the_hotbar()
    {
        var content = OnlineServerHarness.BuildContent();
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        // The content of this test defines no spell: a removed one must survive the next save too.
        var spell = Guid.Parse("e2201000-0000-4000-8000-0000000000aa");
        var record = TestData.Character(characterId: Guid.Parse("d2000000-0000-4000-8000-0000000000ae"));
        record = record.WithState(
            record.State
                .With(new CryBits.Persistence.Models.ModuleSaveSection(
                    "rpg.spellbook", 1, $$"""{"slots":[{"spell":{"value":"{{spell}}"},"readyAtTick":45}]}"""))
                .With(new CryBits.Persistence.Models.ModuleSaveSection(
                    "rpg.hotbar", 1, $$"""{"slots":[{},{},{},{"item":{"value":"{{spell}}"},"type":"Spell"}]}""")),
            record.ContentRevision,
            record.UpdatedAt,
            record.LastSeenAt);
        var spawner = new CharacterSpawner();

        var result = spawner.Spawn(zone, content, SpawnRequest(record));

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : string.Empty);
        var book = zone.World.Read<Spellbook>(result.Value);
        var slot = book.Slots[book.IndexOf(new ContentId<SpellDefinition>(spell))];
        Assert.Equal(45, slot.ReadyAtTick.Value);
        Assert.Equal(SlotType.Spell, zone.World.Read<HotbarState>(result.Value).Slots[3].Type);
    }

    [Fact]
    public void Spawn_restores_the_durable_quest_log()
    {
        var content = OnlineServerHarness.BuildContent();
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        var quest = new ContentId<QuestDefinition>(Guid.Parse("d1000000-0000-4000-8000-0000000000aa"));
        var record = TestData.Character(characterId: Guid.Parse("d2000000-0000-4000-8000-0000000000aa"));
        record = record.WithState(
            record.State.With(new CryBits.Persistence.Models.ModuleSaveSection(
                "rpg.quest_log",
                1,
                $$"""{"entries":[{},{},{"quest":{"value":"{{quest.Value}}"},"kills0":1,"kills1":2,"done":true}]}""")),
            record.ContentRevision,
            record.UpdatedAt,
            record.LastSeenAt);
        var spawner = new CharacterSpawner();

        var result = spawner.Spawn(zone, content, SpawnRequest(record));

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : string.Empty);
        var log = zone.World.Read<QuestLog>(result.Value);
        Assert.Equal(2, log.IndexOf(quest));
        var entry = log[2];
        Assert.Equal(quest, entry.Quest);
        Assert.Equal(1, entry.Kills(0));
        Assert.Equal(2, entry.Kills(1));
        Assert.True(entry.Done);
    }

    [Fact]
    public void Spawn_restores_saved_module_sections_and_keeps_unknown_ones_untouched()
    {
        var content = OnlineServerHarness.BuildContent();
        var model = new GameBuilder()
            .Add<RpgShared>()
            .Add<MiningShared>()
            .AddServer<MiningServer>()
            .Build();
        var world = new CryBits.Simulation.Ecs.World();
        model.Server().RegisterComponents(world);
        var zone = new ZoneState(
            TestData.Zone,
            world,
            content,
            new ZoneSpatialIndex(),
            7);
        var record = TestData.Character("Alice", characterId: Guid.Parse("d2000000-0000-4000-8000-0000000000ac"));
        record = record.WithState(
            record.State with
            {
                Sections =
                [
                    .. record.State.Sections,
                    new CryBits.Persistence.Models.ModuleSaveSection("mygame.mining", 1, "{\"level\":3,\"experience\":25}"),
                    new CryBits.Persistence.Models.ModuleSaveSection("mygame.removed", 1, "{\"kept\":true}"),
                ],
            },
            record.ContentRevision,
            record.UpdatedAt,
            record.LastSeenAt);
        var spawner = new CharacterSpawner();

        var result = spawner.Spawn(zone, content, SpawnRequest(record));

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : string.Empty);
        Assert.Equal(new MiningSkill(3, 25), zone.World.Read<MiningSkill>(result.Value));
        Assert.Contains(record.State.Sections, section => section.Name == "mygame.removed");
    }

    [Fact]
    public void Spawn_applies_the_saved_look_and_keeps_the_class_sprite_fallback()
    {
        var content = OnlineServerHarness.BuildContent();
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        var record = TestData.Character("Alice", characterId: Guid.Parse("d2000000-0000-4000-8000-0000000000ab"));
        record = record.WithState(
            record.State.WithLook(OnlineServerHarness.SecondLookId),
            record.ContentRevision,
            record.UpdatedAt,
            record.LastSeenAt);
        var spawner = new CharacterSpawner();

        var result = spawner.Spawn(zone, content, SpawnRequest(record));

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : string.Empty);
        var appearance = zone.World.Read<Appearance>(result.Value);
        Assert.Equal(
            new CryBits.Core.Ids.ContentId<LookDefinition>(OnlineServerHarness.SecondLookId),
            appearance.Look);
        Assert.Equal(
            content.Definitions.Classes.Get(TestData.ClassId).Sprite,
            appearance.Sprite);
    }

    [Fact]
    public void Spawn_treats_a_static_blocked_tile_as_occupied()
    {
        var content = OnlineServerHarness.BuildContent([new TilePosition(4, 5)]);
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        var spawner = new CharacterSpawner();
        var spawn = SpawnRequest(TestData.Character("Alice", characterId: Guid.Parse("d2000000-0000-4000-8000-000000000002")));

        var result = spawner.Spawn(zone, content, spawn);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : string.Empty);
        Assert.NotEqual(new TilePosition(4, 5), zone.World.Read<Position>(result.Value).Tile);
        Assert.Equal(1, zone.Spatial.Count);
    }

    [Fact]
    public void Spawn_fails_cleanly_when_no_tile_nearby_is_open()
    {
        var content = OnlineServerHarness.BuildContent(
            [.. from x in Enumerable.Range(0, 13) from y in Enumerable.Range(0, 14) select new TilePosition(x, y)]);
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        var spawner = new CharacterSpawner();
        var spawn = SpawnRequest(TestData.Character("Alice", characterId: Guid.Parse("d2000000-0000-4000-8000-000000000005")));

        var result = spawner.Spawn(zone, content, spawn);

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.NoSpawnTile, result.Error.Code);
        Assert.Equal(0, zone.World.Entities.AliveCount);
        Assert.Equal(0, zone.Spatial.Count);
    }

    [Fact]
    public void Spawn_rolls_back_the_entity_when_component_registration_fails_partway()
    {
        var content = OnlineServerHarness.BuildContent();
        var world = new CryBits.Simulation.Ecs.World();
        world.Components.Register<Position>(ComponentId.Position);
        var zone = new ZoneState(
            TestData.Zone,
            world,
            content,
            new ZoneSpatialIndex(),
            7);
        var spawner = new CharacterSpawner();
        var spawn = SpawnRequest(TestData.Character("Alice", characterId: Guid.Parse("d2000000-0000-4000-8000-000000000006")));

        var result = spawner.Spawn(zone, content, spawn);

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.MissingState, result.Error.Code);
        Assert.Equal(0, zone.World.Entities.AliveCount);
        Assert.Equal(0, zone.Spatial.Count);
    }

    [Fact]
    public void Spawn_rejects_content_without_a_map_catalog()
    {
        var content = OnlineServerHarness.BuildContent();
        var withoutMaps = new ContentSnapshot(
            content.Revision,
            content.SchemaVersion,
            content.Definitions,
            MapCatalog.Empty,
            content.Assets,
            content.Rules,
            content.Localization);
        ZoneState zone = ReplicationTestKit.NewZone(withoutMaps, zoneId: TestData.Zone);
        var spawner = new CharacterSpawner();
        var spawn = SpawnRequest(TestData.Character("Alice", characterId: Guid.Parse("d2000000-0000-4000-8000-000000000007")));

        var result = spawner.Spawn(zone, withoutMaps, spawn);

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.ContentNotReady, result.Error.Code);
        Assert.Equal(0, zone.World.Entities.AliveCount);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Entering_brings_a_restored_member_online_and_leaves_the_others_offline(bool leaderEnters)
    {
        var content = OnlineServerHarness.BuildContent();
        var saved = new PartyRegistry(PartyRules.Default);
        EntityKey[] members = [new EntityKey(LeaderId), new EntityKey(MemberId)];
        Assert.True(saved.Restore(new PartyId(1), members[0], members));
        var registry = new PartyRegistry(PartyRules.Default);
        Assert.True(registry.TryRead(saved.Write()));

        var spawner = new CharacterSpawner(registry);
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        CharacterRecord entering = leaderEnters
            ? TestData.Character("Alice", characterId: LeaderId)
            : TestData.Character("Bob", characterId: MemberId);
        var tick = new Tick(10);
        var spawn = spawner.Spawn(zone, content, SpawnRequest(entering), tick);
        Assert.True(spawn.IsSuccess, spawn.IsFailure ? spawn.Error.Code : string.Empty);

        var afterLeaderGrace = new Tick(tick.Value + PartyRules.Default.LeaderOfflineGraceTicks + 1);
        Assert.Equal(leaderEnters ? 0 : 1, registry.Advance(afterLeaderGrace));
        Assert.Equal(leaderEnters, registry.TryGetParty(members[0], out _));
    }

    private static CharacterRecord ClassStartRecord(string name, Guid characterId)
    {
        var baseRecord = TestData.Character(name, characterId: characterId);
        return baseRecord with
        {
            State = baseRecord.State with
            {
                Zone = OtherZone,
                Map = OtherMap,
                World = WorldPosition.FromTile(new TilePosition(9, 9)),
                Facing = Direction.Left,
            },
        };
    }

    private static CharacterSpawnRequest SpawnRequest(CharacterRecord record)
    {
        var spawn = TestSpawns.Spawn(record, new EntityKey(record.Id));
        return spawn;
    }

    private static void Occupy(ZoneState zone, int x, int y)
    {
        EntityHandle handle = zone.World.Create(EntityKey.New());
        var position = new Position(
            TestData.Map,
            new TilePosition(x, y).ToWorldCenter(),
            Direction.Down);
        _ = zone.World.Add(handle, position);
        zone.Spatial.Add(handle, position, collidable: false);
    }

    [Fact]
    public void Spawn_uses_class_start_when_the_saved_zone_differs_and_reconciles_the_index()
    {
        var content = OnlineServerHarness.BuildContent();
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        var spawner = new CharacterSpawner();
        CharacterRecord record = TestData.Character() with
        {
            State = TestData.Character().State with
            {
                Zone = OtherZone,
                Map = OtherMap,
                World = WorldPosition.FromTile(new TilePosition(9, 9)),
                Facing = Direction.Left,
            },
        };
        var spawn = TestSpawns.Spawn(record, EntityKey.New());

        var result = spawner.Spawn(zone, content, spawn);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : string.Empty);
        EntityHandle handle = result.Value;
        Assert.Equal(new TilePosition(4, 5), zone.World.Read<Position>(handle).Tile);
        Assert.Equal(TestData.Map, zone.World.Read<Position>(handle).Map);
        Assert.Equal(Direction.Down, zone.World.Read<Position>(handle).Facing);
        Assert.Equal(0, zone.World.Read<MovementState>(handle).Heading);
        Assert.True(zone.World.Has<Appearance>(handle));
        Assert.True(zone.World.Has<PlayerProfile>(handle));
        Assert.True(zone.World.Has<VitalPools>(handle));
        Assert.True(zone.World.Has<ProgressionState>(handle));
        Assert.True(zone.World.Has<InventoryState>(handle));
        Assert.True(zone.World.Has<EquipmentState>(handle));
        Assert.True(zone.World.Has<HotbarState>(handle));
        Assert.Equal(1, zone.Spatial.Count);
    }

    [Fact]
    public void Spawn_fails_loudly_when_the_class_is_missing_from_content()
    {
        var content = OnlineServerHarness.BuildContent();
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        var spawner = new CharacterSpawner();
        CharacterRecord record = TestData.Character() with
        {
            State = TestData.Character().State with { ClassId = MissingClass },
        };
        var spawn = TestSpawns.Spawn(record, EntityKey.New());

        var result = spawner.Spawn(zone, content, spawn);

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.ContentNotReady, result.Error.Code);
        Assert.Equal(0, zone.World.Entities.AliveCount);
    }


    [Fact]
    public void Spawn_refuses_when_the_assigned_staff_role_is_missing_from_content()
    {
        var content = OnlineServerHarness.BuildContent();
        ZoneState zone = ReplicationTestKit.NewZone(content, zoneId: TestData.Zone);
        var record = TestData.Character("Alice", characterId: Guid.Parse("d2000000-0000-4000-8000-0000000000af"));
        Guid missingRole = Guid.Parse("e31002a0-0000-4000-8000-00000000beef");
        var spawn = new CharacterSpawnRequest(record, new EntityKey(record.Id), 0, missingRole);
        var logger = new MessageLogger();

        var result = new CharacterSpawner(logger: logger).Spawn(zone, content, spawn);

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.MissingRole, result.Error.Code);
        Assert.Equal(0, zone.World.Entities.AliveCount);
        Assert.Contains(logger.Messages, message => message.Contains(missingRole.ToString("D"), StringComparison.Ordinal));
    }

    private sealed class MessageLogger : ILogger<CharacterSpawner>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }
}
