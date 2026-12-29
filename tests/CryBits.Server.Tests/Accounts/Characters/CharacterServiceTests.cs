using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Results;
using CryBits.Persistence.Repositories;
using CryBits.Server.Accounts.Characters;
using CryBits.Server.Saving;
using CryBits.Server.Sessions;
using CryBits.Server.Sessions.Drain;

namespace CryBits.Server.Tests.Accounts.Characters;

/// <summary>Verifies list, create, select, save, and party restoration.</summary>
public sealed class CharacterServiceTests
{
    [Fact]
    public async Task Lists_characters_by_account()
    {
        var repository = new FakeCharacterRepository();
        repository.Characters[TestData.CharacterId] = TestData.Character();
        var service = Service(repository);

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
        var service = Service(repository);
        var request = new CreateCharacterRequest(
            "  Bob  ",
            TestData.ClassId,
            TestData.Zone,
            TestData.Map,
            new TilePosition(1, 2),
            new WorldPosition(WorldUnits.PerTile, 2 * WorldUnits.PerTile),
            Direction.Right,
            TestData.Revision
        );

        var result = await service.CreateAsync(TestData.AccountId, request, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal("Bob", result.Value.NameDisplay);
        Assert.Equal("BOB", result.Value.NameNormalized);
        Assert.Equal(0, result.Value.Version);
        Assert.Single(repository.Characters);
    }

    [Fact]
    public async Task Creates_a_character_with_the_chosen_look()
    {
        var repository = new FakeCharacterRepository();
        var service = Service(repository);
        var lookId = Guid.Parse("c1000000-0000-4000-8000-000000000001");
        var request = new CreateCharacterRequest(
            "Bob",
            TestData.ClassId,
            TestData.Zone,
            TestData.Map,
            new TilePosition(1, 2),
            new WorldPosition(WorldUnits.PerTile, 2 * WorldUnits.PerTile),
            Direction.Right,
            TestData.Revision,
            LookId: lookId
        );

        var result = await service.CreateAsync(TestData.AccountId, request, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(lookId, result.Value.State.LookId);
    }

    [Fact]
    public async Task Rejects_an_empty_character_name()
    {
        var service = Service(new FakeCharacterRepository());
        var request = new CreateCharacterRequest(
            "   ",
            TestData.ClassId,
            TestData.Zone,
            TestData.Map,
            TilePosition.Zero,
            WorldPosition.Zero,
            Direction.Down,
            TestData.Revision
        );

        var result = await service.CreateAsync(TestData.AccountId, request, TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.InvalidName, result.Error.Code);
    }

    [Fact]
    public async Task Duplicate_character_name_is_refused_as_taken()
    {
        var repository = new FakeCharacterRepository();
        repository.Characters[TestData.CharacterId] = TestData.Character("Alice");
        var service = Service(repository);
        var request = new CreateCharacterRequest(
            "alice",
            TestData.ClassId,
            TestData.Zone,
            TestData.Map,
            TilePosition.Zero,
            WorldPosition.Zero,
            Direction.Down,
            TestData.Revision
        );

        var result = await service.CreateAsync(TestData.AccountId, request, TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.NameTaken, result.Error.Code);
    }

    [Fact]
    public async Task Rejects_a_character_owned_by_another_account()
    {
        var repository = new FakeCharacterRepository();
        var record = TestData.Character();
        repository.Characters[record.Id] = record;
        var service = Service(repository);

        var result = await service.SelectAsync(
            Guid.CreateVersion7(),
            record.Id,
            0,
            TestContext.Current.CancellationToken
        );

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.NotOwned, result.Error.Code);
    }

    [Fact]
    public async Task Missing_character_fails_loudly()
    {
        var service = Service(new FakeCharacterRepository());

        var result = await service.SelectAsync(
            TestData.AccountId,
            TestData.CharacterId,
            0,
            TestContext.Current.CancellationToken
        );

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.NotFound, result.Error.Code);
    }

    [Fact]
    public async Task Saves_a_snapshot_at_the_loaded_version()
    {
        var repository = new FakeCharacterRepository();
        repository.Characters[TestData.CharacterId] = TestData.Character();
        var service = Service(repository);
        var spawn = (
            await service.SelectAsync(
                TestData.AccountId,
                TestData.CharacterId,
                0,
                TestContext.Current.CancellationToken
            )
        ).Value;
        var snapshot = new SessionCharacter(spawn);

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
        var service = Service(repository);

        await service.SelectAsync(TestData.AccountId, TestData.CharacterId, 0, TestContext.Current.CancellationToken);

        Assert.False(repository.ObservedTickThread);
    }

    [Fact]
    public async Task Parallel_creates_stop_at_the_character_cap()
    {
        var service = Service(new FakeCharacterRepository());
        var request = new CreateCharacterRequest(
            "Hero",
            TestData.ClassId,
            TestData.Zone,
            new MapId(Guid.CreateVersion7()),
            default,
            default,
            default,
            new ContentRevision(Guid.CreateVersion7())
        );

        var results = await Task.WhenAll(
            Enumerable
                .Range(0, CharacterService.MaxPerAccount * 2)
                .Select(index =>
                    Task.Run(
                        () =>
                            service.CreateAsync(
                                TestData.AccountId,
                                request with
                                {
                                    DisplayName = $"Hero{index}",
                                },
                                TestContext.Current.CancellationToken
                            ),
                        TestContext.Current.CancellationToken
                    )
                )
        );

        Assert.Equal(CharacterService.MaxPerAccount, results.Count(result => result.IsSuccess));
    }

    [Fact]
    public async Task Staff_role_read_failure_fails_selection_and_is_logged()
    {
        var characterRepository = new FakeCharacterRepository();
        var record = TestData.Character();
        characterRepository.Characters[record.Id] = record;
        var staffRoles = new FakeStaffRoleRepository
        {
            GetFailure = Persistence.Records.PersistenceErrors.InvalidStateError("role store down"),
        };
        var logger = new RecordingCharacterLogger();
        var service = new CharacterService(
            new FakePersistenceStoreFactory(new FakeAccountRepository(), characterRepository, staffRoles: staffRoles),
            logger: logger
        );

        var result = await service.SelectAsync(TestData.AccountId, record.Id, 0, TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure);
        Assert.Equal(CharacterErrors.PersistenceFailed, result.Error.Code);
        Assert.Contains(logger.Messages, message =>
            message.Contains(TestData.AccountId.ToString("D"), StringComparison.Ordinal)
        );
        Assert.Contains(logger.Messages, message =>
            message.Contains(Persistence.Records.PersistenceErrors.InvalidState, StringComparison.Ordinal)
        );
    }

    private sealed class RecordingCharacterLogger : Microsoft.Extensions.Logging.ILogger<CharacterService>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel,
            Microsoft.Extensions.Logging.EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        ) => Messages.Add(formatter(state, exception));
    }

    private static CharacterService Service(ICharacterRepository repository) =>
        new(new FakePersistenceStoreFactory(new FakeAccountRepository(), repository));
}

/// <summary>Verifies the drain-time character save.</summary>
public sealed class SessionDrainerTests
{
    [Fact]
    public async Task Drain_saves_the_character()
    {
        var characters = new FakeCharacterSessionPersistence();
        var drainer = new SessionDrainer(
            characters,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SessionDrainer>.Instance
        );
        var actor = TestActorFactory.Create();
        var spawn = TestSpawns.Spawn(TestData.Character(), EntityKey.New());
        var context = new SessionDrainContext(
            actor.Id,
            SessionCloseReason.ClientRequest,
            TestData.AccountId,
            new SessionCharacter(spawn),
            actor.Observer
        );

        await drainer.EnqueueCharacterSnapshotAsync(context, TestContext.Current.CancellationToken);

        Assert.NotNull(characters.Flushed);
    }
}

internal sealed class FakeCharacterSessionPersistence : ICharacterSessionPersistence
{
    public SessionCharacter? Flushed { get; private set; }

    public ValueTask<Result> EnqueueAsync(SessionCharacter snapshot, CancellationToken cancellationToken = default)
    {
        Flushed = snapshot;
        return ValueTask.FromResult(Result.Ok());
    }
}
