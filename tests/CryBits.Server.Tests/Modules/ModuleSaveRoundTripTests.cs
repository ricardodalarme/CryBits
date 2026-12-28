using CryBits.Content.Catalogs;
using CryBits.Content.Localization;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Movement;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Saving;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Persistence.EntityFrameworkCore.Json;
using CryBits.Server.Accounts.Characters;
using CryBits.Server.Saving;
using CryBits.Server.Tests.Integration;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;
using Mining.Server;
using Mining.Shared;

namespace CryBits.Server.Tests.Modules;

/// <summary>Proves a module component survives a save, a restart, and a reload.</summary>
public sealed class ModuleSaveRoundTripTests
{
    private static readonly DateTimeOffset Written = DateTimeOffset.UnixEpoch.AddHours(2);
    private static readonly ContentId<OreDefinition> Copper = new(Guid.Parse("0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5b"));

    private static GameModel Model() =>
        new GameBuilder().Add<RpgShared>().Add<MiningShared>().AddServer<MiningServer>().Build();

    [Fact]
    public void Mining_level_survives_a_save_restart_and_reload()
    {
        var content = OnlineServerHarness.BuildContent();
        var model = Model();
        var record = TestData.Character("Alice", characterId: Guid.Parse("d3000000-0000-4000-8000-0000000000a1"));
        var spawner = new CharacterSpawner();

        // First life: spawn the character, give it mining progress, and extract a snapshot.
        var firstZone = NewZone(model, content);
        var spawn = TestSpawns.Spawn(record, new EntityKey(record.Id));
        var first = spawner.Spawn(firstZone, content, spawn);
        Assert.True(first.IsSuccess);
        Assert.True(firstZone.World.Add(first.Value, new MiningSkill(2, 75)));
        var sink = new RecordingSink();
        var system = new CharacterSaveSystem(sink);
        var tick = new Tick(5);
        var context = new SystemContext(
            firstZone.World,
            content,
            TickContext.Create(tick, new TickRate(30), content.Revision, 7),
            firstZone.Spatial,
            firstZone.Random
        );
        system.Execute(in context);
        var snapshot = Assert.Single(sink.Snapshots);

        // Save: project onto the loaded record and round-trip the durable JSON document.
        Assert.True(
            CharacterSaves.TryApply(
                record,
                in snapshot,
                Written,
                record.State.PlayedTicks,
                out var saved,
                out var error
            ),
            error
        );
        var json = CharacterStateJson.Serialize(saved.State);
        var decoded = CharacterStateJson.TryDeserialize(json);
        Assert.True(decoded.IsSuccess);
        var reloaded = saved.WithState(decoded.Value, saved.ContentRevision, saved.UpdatedAt, saved.LastSeenAt);

        // Second life: spawn from the reloaded record into a fresh world and check the skill returned.
        var secondZone = NewZone(model, content);
        var respawn = TestSpawns.Spawn(reloaded, new EntityKey(reloaded.Id));
        var second = spawner.Spawn(secondZone, content, respawn);
        Assert.True(second.IsSuccess);
        Assert.Equal(new MiningSkill(2, 75), secondZone.World.Read<MiningSkill>(second.Value));
    }

    [Fact]
    public void An_old_saved_absolute_mining_cooldown_does_not_block_mining_after_restart()
    {
        var content = ContentWithOre();
        var model = Model();
        var record = TestData.Character("Alice", characterId: Guid.Parse("d3000000-0000-4000-8000-0000000000a2"));
        record = record.WithState(
            record.State with
            {
                Sections =
                [
                    .. record.State.Sections,
                    // The first save format stored the server's absolute ready tick.
                    new Persistence.Models.ModuleSaveSection(
                        "mygame.mining",
                        1,
                        /*lang=json,strict*/
                        "{\"level\":2,\"experience\":75,\"readyAt\":1000000}"
                    ),
                ],
            },
            record.ContentRevision,
            record.UpdatedAt,
            record.LastSeenAt
        );
        var restarted = NewZone(model, content);
        var spawn = TestSpawns.Spawn(record, new EntityKey(record.Id));
        var spawner = new CharacterSpawner();
        var restored = spawner.Spawn(restarted, content, spawn);
        Assert.True(restored.IsSuccess);
        Assert.Equal(new MiningSkill(2, 75, 0), restarted.World.Read<MiningSkill>(restored.Value));

        var player = restarted.World.Read<Position>(restored.Value);
        var node = restarted.World.Create(new EntityKey(Guid.Parse("d3000000-0000-4000-8000-0000000000a3")));
        restarted.World.Add(
            node,
            new Position(TestData.Map, player.Tile.Translate(1, 0).ToWorldCenter(), Direction.Down)
        );
        restarted.World.Add(node, new OreNode(Copper));
        var commands = new CommandBuffer();
        commands.Add(new PlayerCommand<Mine>(restored.Value, 1, new Mine(node)));
        var context = new SystemContext(
            restarted.World,
            content,
            TickContext.Create(new Tick(1), new TickRate(30), content.Revision, 7),
            restarted.Spatial,
            restarted.Random,
            commands,
            new EventBuffer(),
            null
        );

        new MiningSystem(new MiningOptions()).Execute(in context);

        Assert.Equal(new MiningSkill(3, 0, 20), restarted.World.Read<MiningSkill>(restored.Value));
    }

    private static ContentSnapshot ContentWithOre()
    {
        var content = OnlineServerHarness.BuildContent();
        var definitions = content.Definitions.With(
            new DefinitionCatalog<OreDefinition>([
                new OreDefinition
                {
                    Id = Copper,
                    Name = new LocalizationKey("ore.copper.name"),
                    Experience = 25,
                },
            ])
        );
        return content.WithDefinitions(definitions);
    }

    private static ZoneState NewZone(GameModel model, ContentSnapshot content)
    {
        var world = new Simulation.Ecs.World();
        model.Server().RegisterComponents(world);
        return new ZoneState(TestData.Zone, world, content, new ZoneSpatialIndex(), 7);
    }

    private sealed class RecordingSink : ICharacterSaveSink
    {
        public List<CharacterSave> Snapshots { get; } = [];

        public bool TryEnqueue(in CharacterSave snapshot)
        {
            Snapshots.Add(snapshot);
            return true;
        }
    }
}
