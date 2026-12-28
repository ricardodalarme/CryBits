using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Variables;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Server.Saving;
using CryBits.Server.Setup;
using CryBits.Simulation.State;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Tests.Saving;

/// <summary>Verifies world-scope variables persist across server restarts via SQLite.</summary>
public sealed class SavedStateServiceTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"crybits-worldvars-{Guid.NewGuid():N}.db");

    public void Dispose()
    {
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }

    /// <summary>World-scope variables written during one run are flushed on stop and restored on the next start.</summary>
    [Fact]
    public async Task World_variables_survive_server_restart()
    {
        var ct = TestContext.Current.CancellationToken;
        var connectionString = $"Data Source={_dbPath};Pooling=False";

        await using (var setup = new SqliteCryBitsDbContext(connectionString))
        {
            await setup.Database.MigrateAsync(ct);
        }

        var factory = new EfPersistenceStoreFactory(() => EfPersistenceStore.CreateSqlite(connectionString));

        // First server run: players donate logs and flip a world switch.
        var store1 = new VariableStore();
        await using (
            var service1 = new SavedStateService(
                new SavedStates([store1]),
                factory,
                NullLogger<SavedStateService>.Instance,
                flushInterval: TimeSpan.FromMinutes(5)
            )
        )
        {
            await service1.StartAsync(ct);
            store1.ApplyOperation(VariableScope.World, Guid.Empty, "town_logs", VariableOperation.Add, 50);
            store1.ApplyOperation(VariableScope.World, Guid.Empty, "town_logs", VariableOperation.Add, 50);
            store1.SetSwitch(VariableScope.World, Guid.Empty, "bridge_repaired", true);
            await service1.StopAsync(ct);
        }

        // Second server run: brand-new VariableStore starts up and restores from SQLite.
        var store2 = new VariableStore();
        await using var service2 = new SavedStateService(
            new SavedStates([store2]),
            factory,
            NullLogger<SavedStateService>.Instance,
            flushInterval: TimeSpan.FromMinutes(5)
        );
        await service2.StartAsync(ct);
        Assert.Equal(100L, store2.GetWorldNumber("town_logs"));
        Assert.True(store2.GetWorldSwitch("bridge_repaired"));
        await service2.StopAsync(ct);
    }

    /// <summary>A party formed in one run is there, with its leader and members, in the next.</summary>
    [Fact]
    public async Task Parties_survive_a_server_restart()
    {
        var ct = TestContext.Current.CancellationToken;
        var connectionString = $"Data Source={_dbPath};Pooling=False";

        await using (var setup = new SqliteCryBitsDbContext(connectionString))
        {
            await setup.Database.MigrateAsync(ct);
        }

        var factory = new EfPersistenceStoreFactory(() => EfPersistenceStore.CreateSqlite(connectionString));
        var leader = new EntityKey(Guid.Parse("d4000000-0000-4000-8000-000000000001"));
        var member = new EntityKey(Guid.Parse("d4000000-0000-4000-8000-000000000002"));

        var before = new PartyRegistry(PartyRules.Default);
        await using (
            var service = new SavedStateService(
                new SavedStates([before]),
                factory,
                NullLogger<SavedStateService>.Instance,
                flushInterval: TimeSpan.FromMinutes(5)
            )
        )
        {
            await service.StartAsync(ct);
            Assert.True(before.TryInvite(new Tick(1), leader, member, out _));
            Assert.True(before.TryAccept(new Tick(2), leader, member, out _));
            await service.StopAsync(ct);
        }

        var after = new PartyRegistry(PartyRules.Default);
        await using (
            var service = new SavedStateService(
                new SavedStates([after]),
                factory,
                NullLogger<SavedStateService>.Instance,
                flushInterval: TimeSpan.FromMinutes(5)
            )
        )
        {
            await service.StartAsync(ct);
            await service.StopAsync(ct);
        }

        Assert.True(before.TryGetParty(leader, out var formed));
        Assert.True(after.TryGetParty(member, out var restored));
        Assert.Equal(formed.Id, restored.Id);
        Assert.Equal(leader, restored.Leader);
        Assert.Equal(before.Write(), after.Write());

        // A new party never takes the identity of a saved one.
        var third = new EntityKey(Guid.Parse("d4000000-0000-4000-8000-000000000003"));
        var fourth = new EntityKey(Guid.Parse("d4000000-0000-4000-8000-000000000004"));
        Assert.True(after.TryInvite(new Tick(1), third, fourth, out _));
        Assert.True(after.TryAccept(new Tick(2), third, fourth, out _));
        Assert.True(after.TryGetParty(third, out var next));
        Assert.NotEqual(restored.Id, next.Id);

        // Nobody is connected after a restart, so an absent leader's party dissolves like after a disconnect.
        _ = after.Advance(new Tick(PartyRules.DefaultLeaderOfflineGraceTicks));
        Assert.False(after.TryGetParty(member, out _));
    }

    /// <summary>A corrupt persisted world_variables JSON row is preserved untouched instead of overwritten.</summary>
    [Fact]
    public async Task Corrupt_world_variables_row_is_preserved_on_shutdown()
    {
        var ct = TestContext.Current.CancellationToken;
        var connectionString = $"Data Source={_dbPath};Pooling=False";

        await using (var setup = new SqliteCryBitsDbContext(connectionString))
        {
            await setup.Database.MigrateAsync(ct);
        }

        var factory = new EfPersistenceStoreFactory(() => EfPersistenceStore.CreateSqlite(connectionString));
        const string CorruptPayload = "{not valid json";
        await using (var seed = await factory.OpenScopeAsync(ct))
        {
            await seed.WorldVariables.SaveAsync(VariableStore.SavedKey, CorruptPayload, DateTimeOffset.UtcNow, ct);
        }

        var store = new VariableStore();
        await using (
            var service = new SavedStateService(
                new SavedStates([store]),
                factory,
                NullLogger<SavedStateService>.Instance,
                flushInterval: TimeSpan.FromMinutes(5)
            )
        )
        {
            await service.StartAsync(ct);
            store.SetNumber(VariableScope.World, Guid.Empty, "town_logs", 42);
            await service.StopAsync(ct);
        }

        await using var verify = await factory.OpenScopeAsync(ct);
        var preserved = await verify.WorldVariables.GetAsync(VariableStore.SavedKey, ct);
        Assert.NotNull(preserved);
        Assert.Equal(CorruptPayload, preserved.StateJson);
    }
}
