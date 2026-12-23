using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Persistence.EntityFrameworkCore.Json;
using CryBits.Persistence.Models;
using CryBits.Server.Characters;
using CryBits.Server.Persistence;
using CryBits.Server.Tests.Integration;
using CryBits.Simulation.Domain.Party;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Snapshots;
using CryBits.Simulation.Zones;
using CryBits.Contracts.Modules;
using Mining.Server;
using Mining.Shared;
using Xunit;
using SimulationSnapshot = CryBits.Simulation.Snapshots.CharacterSnapshot;

namespace CryBits.Server.Tests.Modules;

/// <summary>Proves a module component survives a save, a restart, and a reload.</summary>
public sealed class ModuleSaveRoundTripTests
{
    private static readonly DateTimeOffset Written = DateTimeOffset.UnixEpoch.AddHours(2);

    private static GameModel Model() => new GameBuilder()
        .Add<RpgShared>()
        .Add<MiningShared>()
        .AddServer<MiningServer>()
        .Build();

    [Fact]
    public void Mining_level_survives_a_save_restart_and_reload()
    {
        var content = OnlineServerHarness.BuildContent();
        var model = Model();
        var record = TestData.Character("Alice", characterId: Guid.Parse("d3000000-0000-4000-8000-0000000000a1"));
        var spawner = new CharacterSpawner();

        // First life: spawn the character, give it mining progress, and extract a snapshot.
        ZoneState firstZone = NewZone(model, content);
        var spawn = CharacterStateMapper.ToSpawn(record, new EntityKey(record.Id), accessLevel: 0);
        Assert.True(spawn.IsSuccess);
        var first = spawner.Spawn(firstZone, content, spawn.Value);
        Assert.True(first.IsSuccess);
        Assert.True(firstZone.World.Add(first.Value, new MiningSkill(2, 75)));
        var sink = new RecordingSink();
        var system = new CharacterSnapshotSystem(sink);
        var tick = new Tick(5);
        var context = new SystemContext(
            firstZone.World,
            content,
            TickContext.Create(tick, new TickRate(30), content.Revision, 7),
            firstZone.Spatial,
            firstZone.Journal,
            firstZone.Random);
        system.Execute(in context);
        var snapshot = Assert.Single(sink.Snapshots);

        // Save: project onto the loaded record and round-trip the durable JSON document.
        Assert.True(
            CharacterSnapshotProjector.TryProject(record, in snapshot, Written, out var saved, out var error),
            error);
        var json = CharacterStateJson.Serialize(saved.State);
        var decoded = CharacterStateJson.TryDeserialize(json);
        Assert.True(decoded.IsSuccess);
        var reloaded = saved.WithState(decoded.Value, saved.ContentRevision, saved.UpdatedAt, saved.LastSeenAt);

        // Second life: spawn from the reloaded record into a fresh world and check the skill returned.
        ZoneState secondZone = NewZone(model, content);
        var respawn = CharacterStateMapper.ToSpawn(reloaded, new EntityKey(reloaded.Id), accessLevel: 0);
        Assert.True(respawn.IsSuccess);
        var second = spawner.Spawn(secondZone, content, respawn.Value);
        Assert.True(second.IsSuccess);
        Assert.Equal(new MiningSkill(2, 75), secondZone.World.Read<MiningSkill>(second.Value));
    }

    private static ZoneState NewZone(GameModel model, CryBits.Content.Catalogs.ContentSnapshot content)
    {
        var world = new CryBits.Simulation.Ecs.World();
        model.Server().RegisterComponents(world);
        return new ZoneState(
            TestData.Zone,
            world,
            content,
            new ZoneSpatialIndex(),
            new ReplicationJournal(),
            7);
    }

    private sealed class RecordingSink : ICharacterSnapshotSink
    {
        public List<SimulationSnapshot> Snapshots { get; } = [];

        public bool TryEnqueue(in SimulationSnapshot snapshot)
        {
            Snapshots.Add(snapshot);
            return true;
        }
    }
}
