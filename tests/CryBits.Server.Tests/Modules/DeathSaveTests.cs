using CryBits.Content.Catalogs;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Saving;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Persistence.EntityFrameworkCore.Json;
using CryBits.Persistence.Models;
using CryBits.Server.Accounts.Characters;
using CryBits.Server.Saving;
using CryBits.Server.Setup;
using CryBits.Server.Tests.Integration;
using CryBits.Server.Tests.Setup;
using CryBits.Simulation.Game;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Tests.Modules;

/// <summary>A character saved while dead, loaded again by a server that started afresh.</summary>
public sealed class DeathSaveTests
{
    private const long Wait = 3 * 30;

    [Fact]
    public void A_restart_while_dead_does_not_charge_the_death_again()
    {
        var content = OnlineServerHarness.BuildContent();
        var rules = content.Rules with
        {
            Death = new DeathRules { ExperiencePercent = 5, RespawnSeconds = 3 },
        };
        content = new ContentSnapshot(
            content.Revision,
            content.SchemaVersion,
            content.Definitions,
            content.Maps,
            content.Assets,
            rules,
            content.Localization
        );
        var record = TestData.Character("Alice", characterId: Guid.Parse("d3000000-0000-4000-8000-0000000000d1"));

        var first = new Server(content, record);
        first.Write<ProgressionState>(value => value with { Level = 1, Experience = 80 });
        first.Write<VitalPools>(value => value with { Hp = 0 });
        first.PostSimulation(1);
        var charged = first.Read<ProgressionState>().Experience;
        Assert.Equal(75, charged);
        record = first.Save(record);

        // Two restarts during the wait: the tick count starts over each time.
        for (var restart = 0; restart < 2; restart++)
        {
            var next = new Server(content, record);
            next.PostSimulation(1);
            Assert.Equal(charged, next.Read<ProgressionState>().Experience);
            record = next.Save(record);
        }

        var last = new Server(content, record);
        last.PostSimulation(1);
        last.PostSimulation(Wait);
        Assert.True(last.Read<VitalPools>().IsDead);

        last.PostSimulation(Wait + 1);
        Assert.False(last.Read<VitalPools>().IsDead);
        Assert.Equal(charged, last.Read<ProgressionState>().Experience);
    }

    // One start of the production zone with the character spawned from its saved record.
    private sealed class Server
    {
        private readonly ContentSnapshot _content;
        private readonly ProductionServerZoneLayout _layout = new(
            [TestData.Zone],
            new RecordingSink(),
            new BoundedTradeJournal(),
            itemCustody: new AcceptingItemCustody()
        );
        private readonly ZoneState _zone;
        private readonly ZoneTickPlan _plan;
        private readonly EntityHandle _player;

        public Server(ContentSnapshot content, CharacterRecord record)
        {
            _content = content;
            _zone = _layout.Zones[0].Factory!(content);
            _plan = ZoneTickPlan.Create(_zone, _layout.Zones[0].ScheduledSystems);
            var spawn = TestSpawns.Spawn(record);
            _player = new CharacterSpawner().Spawn(_zone, content, spawn).Value;
        }

        public T Read<T>()
            where T : unmanaged => _zone.World.Read<T>(_player);

        public void Write<T>(Func<T, T> change)
            where T : unmanaged
        {
            using var write = _zone.World.Write<T>(_player);
            write.Value = change(write.Value);
        }

        public void PostSimulation(long tick)
        {
            var context = Context(tick);
            _plan.Graph.ExecutePhase(SystemPhase.PostSimulation, in context);
        }

        public CharacterRecord Save(CharacterRecord record)
        {
            var sink = new RecordingSink();
            var context = Context(5);
            new CharacterSaveSystem(sink).Execute(in context);
            var snapshot = Assert.Single(sink.Snapshots);
            Assert.True(
                CharacterSaves.TryApply(
                    record,
                    in snapshot,
                    DateTimeOffset.UnixEpoch.AddHours(2),
                    record.State.PlayedTicks,
                    out var saved,
                    out var error
                ),
                error
            );
            var decoded = CharacterStateJson.TryDeserialize(CharacterStateJson.Serialize(saved.State));
            Assert.True(decoded.IsSuccess);
            return saved.WithState(decoded.Value, saved.ContentRevision, saved.UpdatedAt, saved.LastSeenAt);
        }

        private SystemContext Context(long tick) =>
            new(
                _zone.World,
                _content,
                TickContext.Create(new Tick(tick), new TickRate(30), _content.Revision, _layout.WorldSeed),
                _zone.Spatial,
                _zone.Random,
                _plan.Boundary.Commands,
                _plan.Boundary.Events,
                _plan.Boundary.Structural
            );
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
