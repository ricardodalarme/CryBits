using System.Collections.Immutable;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Results;
using CryBits.Persistence.Models;
using CryBits.Persistence.Repositories;
using CryBits.Server.Characters;
using CryBits.Server.Persistence;
using CryBits.Server.Sessions;

namespace CryBits.Server.Tests.Characters;

internal sealed class FakePartyMembershipService : IPartyService
{
    public PartyRecord? Party { get; set; }

    public List<Guid> Left { get; } = [];

    public Task<Result<PartyRecord?>> GetPartyAsync(
        Guid characterId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Result<PartyRecord?>.Ok(Party));

    public Task<Result> LeaveAsync(Guid characterId, CancellationToken cancellationToken = default)
    {
        Left.Add(characterId);
        return Task.FromResult(Result.Ok());
    }
}

/// <summary>Verifies the single character mapper.</summary>
public sealed class CharacterStateMapperTests
{
    [Fact]
    public void Maps_durable_state_onto_every_spawn_component()
    {
        var record = TestData.Character();

        var result = CharacterStateMapper.ToSpawn(record, EntityKey.New(), accessLevel: 3);

        Assert.True(result.IsSuccess);
        var spawn = result.Value;
        Assert.Equal(record.Id, spawn.CharacterId);
        Assert.Equal(record.AccountId, spawn.AccountId);
        Assert.Equal(7, spawn.Components.Progression.Level);
        Assert.Equal(1234, spawn.Components.Progression.Experience);
        Assert.Equal(5, spawn.Components.Progression.Will);
        Assert.Equal(100, spawn.Components.Vitals.MaxHp);
        Assert.Equal(80, spawn.Components.Vitals.Hp);
        Assert.Equal(TestData.Map, spawn.Components.Position.Map);
        Assert.Equal(Direction.Down, spawn.Components.Position.Facing);
        Assert.Equal("Alice", spawn.Components.Profile.Name.ToString());
        Assert.Equal(3, spawn.Components.Profile.AccessLevel);
        Assert.Equal(1, spawn.Components.Inventory.UsedSlotCount);
        Assert.Equal(1, spawn.Components.Equipment.UsedSlotCount);
        Assert.Equal(1, spawn.Components.Hotbar.UsedSlotCount);
    }

    [Fact]
    public void Round_trips_state_and_record_without_field_loss()
    {
        var record = TestData.Character();
        var spawn = CharacterStateMapper.ToSpawn(record, EntityKey.New(), 0).Value;

        var snapshot = CharacterStateMapper.ToSnapshot(spawn);
        var state = CharacterStateMapper.ToState(spawn);
        var roundTripped = CharacterStateMapper.ToRecord(snapshot);

        Assert.Same(record, roundTripped);
        Assert.Same(record.State, state);
        Assert.Equal(record.Version, snapshot.Version);
        Assert.Equal(spawn.Key, snapshot.Key);
    }

    [Fact]
    public void Null_record_fails_loudly()
    {
        var result = CharacterStateMapper.ToSpawn(null, EntityKey.New(), 0);

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.MissingState, result.Error.Code);
    }

    [Fact]
    public void Empty_entity_key_fails_loudly()
    {
        var result = CharacterStateMapper.ToSpawn(TestData.Character(), EntityKey.Empty, 0);

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.MissingState, result.Error.Code);
    }

    [Fact]
    public void Validation_names_the_missing_required_state()
    {
        var record = TestData.Character();

        Assert.True(CharacterStateMapper.Validate(record).IsSuccess);
        Assert.True(CharacterStateMapper.Validate(record.State).IsSuccess);
    }
}

/// <summary>Verifies list, create, select, save, and party restoration.</summary>
public sealed class CharacterServiceTests
{
    [Fact]
    public async Task Lists_characters_by_account()
    {
        var repository = new FakeCharacterRepository();
        repository.Characters[TestData.CharacterId] = TestData.Character();
        var service = Service(repository, new FakePartyMembershipService());

        var result = await service.ListAsync(TestData.AccountId, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var entry = Assert.Single(result.Value);
        Assert.Equal(TestData.CharacterId, entry.CharacterId);
        Assert.Equal("Alice", entry.Name);
        Assert.Equal(7, entry.Level);
    }

    [Fact]
    public async Task Creates_a_character_with_a_normalized_name_and_version_zero()
    {
        var repository = new FakeCharacterRepository();
        var service = Service(repository, new FakePartyMembershipService());
        var request = new CreateCharacterRequest(
            "  Bob  ",
            TestData.ClassId,
            TestData.Zone,
            TestData.Map,
            new TilePosition(1, 2),
            new WorldPosition(WorldUnits.PerTile, 2 * WorldUnits.PerTile),
            Direction.Right,
            TestData.Revision);

        var result = await service.CreateAsync(TestData.AccountId, request, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal("Bob", result.Value.NameDisplay);
        Assert.Equal("BOB", result.Value.NameNormalized);
        Assert.Equal(0, result.Value.Version);
        Assert.Single(repository.Characters);
    }

    [Fact]
    public async Task Rejects_an_empty_character_name()
    {
        var service = Service(new FakeCharacterRepository(), new FakePartyMembershipService());
        var request = new CreateCharacterRequest(
            "   ",
            TestData.ClassId,
            TestData.Zone,
            TestData.Map,
            TilePosition.Zero,
            WorldPosition.Zero,
            Direction.Down,
            TestData.Revision);

        var result = await service.CreateAsync(TestData.AccountId, request, TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.InvalidName, result.Error.Code);
    }

    [Fact]
    public async Task Duplicate_character_name_is_refused_as_taken()
    {
        var repository = new FakeCharacterRepository();
        repository.Characters[TestData.CharacterId] = TestData.Character("Alice");
        var service = Service(repository, new FakePartyMembershipService());
        var request = new CreateCharacterRequest(
            "alice",
            TestData.ClassId,
            TestData.Zone,
            TestData.Map,
            TilePosition.Zero,
            WorldPosition.Zero,
            Direction.Down,
            TestData.Revision);

        var result = await service.CreateAsync(TestData.AccountId, request, TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.NameTaken, result.Error.Code);
    }

    [Fact]
    public async Task Selects_and_restores_party_membership()
    {
        var repository = new FakeCharacterRepository();
        var record = TestData.Character();
        repository.Characters[record.Id] = record;
        var party = TestData.Party(record.Id);
        var parties = new FakePartyMembershipService { Party = party };
        var service = Service(repository, parties);

        var result = await service.SelectAsync(record.AccountId, record.Id, accessLevel: 1, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(party.Id, result.Value.State.PartyId);
        Assert.Equal(record.Id, result.Value.Record.Id);
    }

    [Fact]
    public async Task Select_removes_a_live_ground_escrow_before_building_the_spawn_components()
    {
        var repository = new FakeCharacterRepository();
        var record = TestData.Character();
        repository.Characters[record.Id] = record;
        var escrow = new RecordingLiveEscrow(record.Id);
        var service = Service(repository, new FakePartyMembershipService(), escrow);

        var result = await service.SelectAsync(
            record.AccountId,
            record.Id,
            accessLevel: 0,
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, escrow.Begins);
        Assert.Equal(1, escrow.Completes);
        Assert.Equal(0, result.Value.Components.Inventory.UsedSlotCount);
        Assert.Empty(result.Value.Record.State.Inventory);
    }

    [Fact]
    public async Task Rejects_a_character_owned_by_another_account()
    {
        var repository = new FakeCharacterRepository();
        var record = TestData.Character();
        repository.Characters[record.Id] = record;
        var service = Service(repository, new FakePartyMembershipService());

        var result = await service.SelectAsync(Guid.CreateVersion7(), record.Id, 0, TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.NotOwned, result.Error.Code);
    }

    [Fact]
    public async Task Missing_character_fails_loudly()
    {
        var service = Service(new FakeCharacterRepository(), new FakePartyMembershipService());

        var result = await service.SelectAsync(TestData.AccountId, TestData.CharacterId, 0, TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task Saves_a_snapshot_at_the_loaded_version()
    {
        var repository = new FakeCharacterRepository();
        repository.Characters[TestData.CharacterId] = TestData.Character();
        var service = Service(repository, new FakePartyMembershipService());
        var spawn = (await service.SelectAsync(TestData.AccountId, TestData.CharacterId, 0, TestContext.Current.CancellationToken)).Value;
        var snapshot = CharacterStateMapper.ToSnapshot(spawn);

        var result = await service.SaveAsync(snapshot, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(4, result.Value.Version);
        Assert.Equal(1, repository.UpdateCount);
    }

    [Fact]
    public async Task Repository_calls_stay_off_the_simulation_tick_thread()
    {
        var repository = new FakeCharacterRepository();
        repository.Characters[TestData.CharacterId] = TestData.Character();
        var service = Service(repository, new FakePartyMembershipService());

        await service.SelectAsync(TestData.AccountId, TestData.CharacterId, 0, TestContext.Current.CancellationToken);

        Assert.False(repository.ObservedTickThread);
    }

    [Fact]
    public async Task Parallel_creates_stop_at_the_character_cap()
    {
        var service = Service(new FakeCharacterRepository(), new FakePartyMembershipService());
        var request = new CreateCharacterRequest(
            "Hero", TestData.ClassId, TestData.Zone, new MapId(Guid.CreateVersion7()),
            default, default, default, new ContentRevision(Guid.CreateVersion7()));

        var results = await Task.WhenAll(Enumerable.Range(0, CharacterService.MaxPerAccount * 2).Select(index =>
            Task.Run(
                () => service.CreateAsync(
                    TestData.AccountId,
                    request with { DisplayName = $"Hero{index}" },
                    TestContext.Current.CancellationToken),
                TestContext.Current.CancellationToken)));

        Assert.Equal(CharacterService.MaxPerAccount, results.Count(result => result.IsSuccess));
    }

    private static CharacterService Service(
        ICharacterRepository repository,
        IPartyService parties,
        ILiveItemCustodyLoad? liveCustody = null) =>
        new(
            new FakePersistenceStoreFactory(new FakeAccountRepository(), repository, new FakePartyRepository()),
            parties,
            liveCustody: liveCustody);
}

/// <summary>A live-custody load stub that records the load ticket and clears the fixture inventory once.</summary>
internal sealed class RecordingLiveEscrow(Guid expectedCharacterId) : ILiveItemCustodyLoad
{
    public int Begins { get; private set; }

    public int Completes { get; private set; }

    public ItemCustodyLoadTicket BeginLoad(Guid characterId)
    {
        Assert.Equal(expectedCharacterId, characterId);
        Begins++;
        return default;
    }

    public CharacterRecord CompleteLoad(in ItemCustodyLoadTicket ticket, CharacterRecord loaded)
    {
        Assert.Equal(expectedCharacterId, loaded.Id);
        Completes++;
        return loaded.WithState(
            loaded.State with { Inventory = [] },
            loaded.ContentRevision,
            loaded.UpdatedAt,
            loaded.LastSeenAt);
    }
}

/// <summary>Verifies the drain-time party leave and trade cancellation.</summary>
public sealed class SessionDrainerTests
{
    [Fact]
    public async Task Drain_leaves_the_party_and_cancels_trade()
    {
        var characters = new FakeCharacterSessionPersistence();
        var parties = new FakePartyMembershipService();
        var trades = new TradeSessionRegistry();
        trades.Register(TestData.CharacterId);
        var drainer = new SessionDrainer(
            characters,
            parties,
            trades,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SessionDrainer>.Instance);
        var actor = TestActorFactory.Create();
        var spawn = CharacterStateMapper.ToSpawn(TestData.Character(), EntityKey.New(), 0).Value;
        var context = new CryBits.Server.Sessions.SessionDrainContext(
            actor.Id,
            CryBits.Server.Sessions.SessionCloseReason.ClientRequest,
            TestData.AccountId,
            CharacterStateMapper.ToSnapshot(spawn),
            actor.Observer);

        await drainer.EnqueueCharacterSnapshotAsync(context, TestContext.Current.CancellationToken);
        await drainer.LeavePartyAsync(context, TestContext.Current.CancellationToken);
        await drainer.CancelTradeAsync(context, TestContext.Current.CancellationToken);

        Assert.NotNull(characters.Flushed);
        Assert.Equal([TestData.CharacterId], parties.Left);
        Assert.Equal(0, trades.ActiveCount);
    }
}

internal sealed class FakeCharacterSessionPersistence : ICharacterSessionPersistence
{
    public CharacterSnapshot? Flushed { get; private set; }

    public ValueTask<Result> EnqueueAsync(CharacterSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        Flushed = snapshot;
        return ValueTask.FromResult(Result.Ok());
    }
}
