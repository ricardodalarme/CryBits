using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Progression;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Server.Requests;
using CryBits.Gameplay.Server.Saving;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Registration;
using CryBits.Persistence.EntityFrameworkCore.Json;
using CryBits.Persistence.Models;
using CryBits.Server.Accounts.Characters;
using CryBits.Server.Saving;
using CryBits.Server.Setup;
using CryBits.Server.Tests.Integration;
using CryBits.Server.Tests.Setup;
using CryBits.Simulation.Buffers;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Game;
using CryBits.Simulation.Modules;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;

namespace CryBits.Server.Tests.Modules;

/// <summary>A waiting level reward through the registry the production server uses.</summary>
public sealed class LevelRewardSaveTests
{
    private static readonly DateTimeOffset Written = DateTimeOffset.UnixEpoch.AddHours(2);

    [Fact]
    public void A_waiting_reward_is_saved_and_paid_exactly_once_after_relogs()
    {
        var content = ContentWithReward();
        var model = new GameBuilder().Add<RpgShared>().AddServer<RpgServer>().Build();
        var record = TestData.Character("Alice", characterId: Guid.Parse("d3000000-0000-4000-8000-0000000000b1"));

        // First life: the character reached level 2 and its reward is still waiting.
        var (zone, player) = Spawn(model, content, record);
        using (var write = zone.World.Write<ProgressionState>(player))
        {
            write.Value = write.Value with { Level = 2 };
        }

        Assert.True(zone.World.Add(player, new PendingLevelReward(2)));
        var points = zone.World.Read<ProgressionState>(player).StatPoints;
        record = Save(zone, content, record);

        // Second life: it is still owed, and paid.
        (zone, player) = Spawn(model, content, record);
        Deliver(zone, content);
        Assert.Equal(points + 4, zone.World.Read<ProgressionState>(player).StatPoints);
        record = Save(zone, content, record);

        // Third life: nothing is paid again.
        (zone, player) = Spawn(model, content, record);
        Deliver(zone, content);
        Assert.Equal(points + 4, zone.World.Read<ProgressionState>(player).StatPoints);
    }

    [Fact]
    public void Starting_over_runs_with_the_declared_writes_the_server_enforces()
    {
        var content = ContentWithTwoClasses(out var other);
        var layout = new ProductionServerZoneLayout(
            [TestData.Zone],
            new RecordingSink(),
            new BoundedTradeJournal(),
            itemCustody: new AcceptingItemCustody()
        );
        var zone = layout.Zones[0].Factory!(content);
        var plan = ZoneTickPlan.Create(zone, layout.Zones[0].ScheduledSystems);
        var record = TestData.Character("Alice", characterId: Guid.Parse("d3000000-0000-4000-8000-0000000000b2"));
        var spawn = TestSpawns.Spawn(record);
        var player = new CharacterSpawner().Spawn(zone, content, spawn).Value;
        using (var write = zone.World.Write<ProgressionState>(player))
        {
            write.Value = write.Value with { Level = 5, StatPoints = 12 };
        }

        plan.Boundary.Commands.Add(new EffectRequest(player, player, new ChangeClassEffect(other)));
        var context = new SystemContext(
            zone.World,
            content,
            TickContext.Create(new Tick(1), new TickRate(30), content.Revision, layout.WorldSeed),
            zone.Spatial,
            zone.Random,
            plan.Boundary.Commands,
            plan.Boundary.Events,
            plan.Boundary.Structural
        );
        plan.Graph.ExecutePhase(SystemPhase.Simulation, in context);

        Assert.Equal(other, zone.World.Read<PlayerProfile>(player).Class);
        Assert.Equal(0, zone.World.Read<ProgressionState>(player).StatPoints);
        Assert.Equal((ushort)5, zone.World.Read<PendingLevelReward>(player).Rewarded);
    }

    private static ContentSnapshot ContentWithTwoClasses(out ContentId<ClassDefinition> other)
    {
        var content = OnlineServerHarness.BuildContent();
        var first = content.Definitions.Classes.Items[0];
        var second = first with
        {
            Id = new ContentId<ClassDefinition>(Guid.Parse("d3000000-0000-4000-8000-0000000000c1")),
            KeepLevelOnChange = false,
        };
        other = second.Id;
        return content.WithDefinitions(
            new DefinitionSet(
                new DefinitionCatalog<ClassDefinition>([.. content.Definitions.Classes.Items, second]),
                content.Definitions.Items,
                content.Definitions.Npcs,
                content.Definitions.Shops,
                content.Definitions.Tilesets
            )
        );
    }

    private static ContentSnapshot ContentWithReward()
    {
        var content = OnlineServerHarness.BuildContent();
        var classes = content.Definitions.Classes.Items.Select(static item =>
            item with
            {
                LevelRewards = [new LevelRewardDefinition { Level = 2, StatPoints = 4 }],
            }
        );
        return content.WithDefinitions(
            new DefinitionSet(
                new DefinitionCatalog<ClassDefinition>(classes),
                content.Definitions.Items,
                content.Definitions.Npcs,
                content.Definitions.Shops,
                content.Definitions.Tilesets
            )
        );
    }

    private static (ZoneState Zone, EntityHandle Player) Spawn(
        GameModel model,
        ContentSnapshot content,
        CharacterRecord record
    )
    {
        var world = new Simulation.Ecs.World();
        model.Server().RegisterComponents(world);
        var zone = new ZoneState(TestData.Zone, world, content, new ZoneSpatialIndex(), 7);
        var spawn = TestSpawns.Spawn(record, new EntityKey(record.Id));
        var player = new CharacterSpawner().Spawn(zone, content, spawn);
        Assert.True(player.IsSuccess);
        return (zone, player.Value);
    }

    private static CharacterRecord Save(ZoneState zone, ContentSnapshot content, CharacterRecord record)
    {
        var sink = new RecordingSink();
        var context = Context(zone, content);
        new CharacterSaveSystem(sink).Execute(in context);
        var snapshot = Assert.Single(sink.Snapshots);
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
        var decoded = CharacterStateJson.TryDeserialize(CharacterStateJson.Serialize(saved.State));
        Assert.True(decoded.IsSuccess);
        return saved.WithState(decoded.Value, saved.ContentRevision, saved.UpdatedAt, saved.LastSeenAt);
    }

    private static void Deliver(ZoneState zone, ContentSnapshot content)
    {
        var context = Context(zone, content);
        new LevelRewardSystem().Execute(in context);
    }

    private static SystemContext Context(ZoneState zone, ContentSnapshot content) =>
        new(
            zone.World,
            content,
            TickContext.Create(new Tick(5), new TickRate(30), content.Revision, 7),
            zone.Spatial,
            zone.Random,
            new CommandBuffer(),
            new EventBuffer(),
            null
        );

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
