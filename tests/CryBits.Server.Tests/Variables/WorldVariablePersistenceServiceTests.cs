using CryBits.Content.Definitions;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Server.Composition;
using CryBits.Server.Variables;
using CryBits.Gameplay.Server.Variables;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CryBits.Server.Tests.Variables;

/// <summary>Verifies world-scope variables persist across server restarts via SQLite.</summary>
public sealed class WorldVariablePersistenceServiceTests : IDisposable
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
        var connectionString = $"Data Source={_dbPath}";

        await using (var setup = new SqliteCryBitsDbContext(connectionString))
        {
            await setup.Database.MigrateAsync(ct);
        }

        var factory = new EfPersistenceStoreFactory(() => EfPersistenceStore.CreateSqlite(connectionString));

        // First server run: players donate logs and flip a world switch.
        var store1 = new VariableStore();
        await using (var service1 = new WorldVariablePersistenceService(
            store1,
            factory,
            NullLogger<WorldVariablePersistenceService>.Instance,
            flushInterval: TimeSpan.FromMinutes(5)))
        {
            await service1.StartAsync(ct);
            store1.ApplyOperation(VariableScope.World, Guid.Empty, "town_logs", VariableOperation.Add, 50);
            store1.ApplyOperation(VariableScope.World, Guid.Empty, "town_logs", VariableOperation.Add, 50);
            store1.SetSwitch(VariableScope.World, Guid.Empty, "bridge_repaired", true);
            await service1.StopAsync(ct);
        }

        // Second server run: brand-new VariableStore starts up and restores from SQLite.
        var store2 = new VariableStore();
        await using (var service2 = new WorldVariablePersistenceService(
            store2,
            factory,
            NullLogger<WorldVariablePersistenceService>.Instance,
            flushInterval: TimeSpan.FromMinutes(5)))
        {
            await service2.StartAsync(ct);
            Assert.Equal(100L, store2.GetWorldNumber("town_logs"));
            Assert.True(store2.GetWorldSwitch("bridge_repaired"));
            await service2.StopAsync(ct);
        }
    }

    /// <summary>A corrupt persisted world_variables JSON row is preserved untouched instead of overwritten.</summary>
    [Fact]
    public async Task Corrupt_world_variables_row_is_preserved_on_shutdown()
    {
        var ct = TestContext.Current.CancellationToken;
        var connectionString = $"Data Source={_dbPath}";

        await using (var setup = new SqliteCryBitsDbContext(connectionString))
        {
            await setup.Database.MigrateAsync(ct);
        }

        var factory = new EfPersistenceStoreFactory(() => EfPersistenceStore.CreateSqlite(connectionString));
        const string corruptPayload = "{not valid json";
        await using (var seed = await factory.OpenScopeAsync(ct))
        {
            await seed.WorldVariables.SaveAsync(
                WorldVariablePersistenceService.DefaultScopeKey,
                corruptPayload,
                DateTimeOffset.UtcNow,
                ct);
        }

        var store = new VariableStore();
        await using (var service = new WorldVariablePersistenceService(
            store,
            factory,
            NullLogger<WorldVariablePersistenceService>.Instance,
            flushInterval: TimeSpan.FromMinutes(5)))
        {
            await service.StartAsync(ct);
            store.SetNumber(VariableScope.World, Guid.Empty, "town_logs", 42);
            await service.StopAsync(ct);
        }

        await using var verify = await factory.OpenScopeAsync(ct);
        var preserved = await verify.WorldVariables.GetAsync(WorldVariablePersistenceService.DefaultScopeKey, ct);
        Assert.NotNull(preserved);
        Assert.Equal(corruptPayload, preserved.StateJson);
    }
}
