using CryBits.Content.Catalogs;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Server.Snapshots;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.Models;
using CryBits.Server.Characters;
using CryBits.Server.Persistence;
using CryBits.Server.Tests.Integration;
using CryBits.Simulation.Ecs.Spatial;
using CryBits.Simulation.Scheduling;
using CryBits.Simulation.Zones;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Server.Tests.Durability;

/// <summary>
/// The whole save route of one character: spawn it, extract it from the world, write it to a real SQLite
/// database, and load it back. Tests read and write components only, never the stored shape.
/// </summary>
internal sealed class SaveHarness : IAsyncDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("crybits-save-").FullName;
    private EfPersistenceStore _store = null!;

    public static async Task<SaveHarness> CreateAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var harness = new SaveHarness();
        var context = new SqliteCryBitsDbContext(
            $"Data Source={Path.Combine(harness._directory, "save.db")};Pooling=False");
        await context.Database.MigrateAsync(cancellationToken);
        harness._store = new EfPersistenceStore(context);
        var created = await harness._store.Accounts.CreateAsync(account, cancellationToken);
        Assert.True(created.IsSuccess);
        return harness;
    }

    public async Task<CharacterRecord> CreateAsync(CharacterRecord record, CancellationToken cancellationToken)
    {
        var created = await _store.Characters.CreateAsync(record, cancellationToken);
        Assert.True(created.IsSuccess, created.IsSuccess ? null : created.Error.Message);
        return created.Value;
    }

    public static (ZoneState Zone, EntityHandle Handle) Spawn(ContentSnapshot content, CharacterRecord record)
    {
        var zone = new ZoneState(TestData.Zone, RpgWorld.Create(), content, new ZoneSpatialIndex(), 7);
        var request = CharacterStateMapper.ToSpawn(record, new EntityKey(record.Id), accessLevel: 0);
        Assert.True(request.IsSuccess, request.IsSuccess ? null : request.Error.Message);
        var spawned = new CharacterSpawner().Spawn(zone, content, request.Value, new Tick(1));
        Assert.True(spawned.IsSuccess, spawned.IsSuccess ? null : spawned.Error.Message);
        return (zone, spawned.Value);
    }

    public async Task<CharacterRecord> SaveAsync(
        ContentSnapshot content,
        ZoneState zone,
        CharacterRecord loaded,
        CancellationToken cancellationToken)
    {
        var sink = new Sink();
        var context = new SystemContext(
            zone.World,
            content,
            TickContext.Create(new Tick(1), new TickRate(30), content.Revision, 7),
            zone.Spatial,
            zone.Random);
        new CharacterSnapshotSystem(sink).Execute(in context);
        var snapshot = Assert.Single(sink.Snapshots);
        Assert.True(
            CharacterSnapshotProjector.TryProject(
                loaded, in snapshot, DateTimeOffset.UtcNow, out var saved, out var error),
            error);
        var updated = await _store.Characters.UpdateAsync(saved, loaded.Version, cancellationToken);
        Assert.True(updated.IsSuccess, updated.IsSuccess ? null : updated.Error.Message);
        var read = await _store.Characters.GetAsync(loaded.Id, cancellationToken);
        Assert.True(read.IsSuccess, read.IsSuccess ? null : read.Error.Message);
        return read.Value;
    }

    public async ValueTask DisposeAsync()
    {
        await _store.DisposeAsync();
        Directory.Delete(_directory, recursive: true);
    }

    private sealed class Sink : ICharacterSnapshotSink
    {
        public List<CharacterSnapshot> Snapshots { get; } = [];

        public bool TryEnqueue(in CharacterSnapshot snapshot)
        {
            Snapshots.Add(snapshot);
            return true;
        }
    }
}
