using CryBits.Content.Definitions;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Persistence.EntityFrameworkCore.Entities;
using CryBits.Persistence.EntityFrameworkCore.Schema;
using CryBits.Persistence.Models;
using Microsoft.EntityFrameworkCore;

#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>
/// Shared seeding helpers for the provider suites.
/// </summary>
internal abstract class ProviderTestDatabase
{
    /// <summary>The provider connection string.</summary>
    public abstract string ConnectionString { get; }

    /// <summary>Creates a store over this database.</summary>
    /// <returns>A new store the caller disposes.</returns>
    public abstract EfPersistenceStore CreateStore();

    /// <summary>Creates a context over this database.</summary>
    /// <returns>A new context the caller disposes.</returns>
    public abstract CryBitsDbContext CreateDbContext();

    /// <summary>Applies the checked-in migrations.</summary>
    /// <returns>A task that completes when the schema is current.</returns>
    public async Task MigrateAsync()
    {
        await using var context = CreateDbContext();
        await EfPersistenceSchema.ApplyMigrationsAsync(context).ConfigureAwait(false);
    }

    /// <summary>Executes raw SQL against this database.</summary>
    /// <param name="sql">The statement or script to run.</param>
    /// <returns>A task that completes when the statement ran.</returns>
    public async Task ExecuteSqlAsync(string sql)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        await using var context = CreateDbContext();
        await context.Database.ExecuteSqlRawAsync(sql).ConfigureAwait(false);
    }

    /// <summary>Seeds an account row.</summary>
    /// <param name="account">The account to store.</param>
    /// <returns>A task that completes when the row is stored.</returns>
    public async Task SeedAsync(AccountRecord account)
    {
        ArgumentNullException.ThrowIfNull(account);
        await using var store = CreateStore();
        var result = await store.Accounts.CreateAsync(account).ConfigureAwait(false);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
    }

    /// <summary>Seeds a character row and its owning account.</summary>
    /// <param name="character">The character to store.</param>
    /// <param name="account">The owning account, or <see langword="null"/> to reuse or create one.</param>
    /// <returns>A task that completes when the rows are stored.</returns>
    public async Task SeedAsync(CharacterRecord character, AccountRecord? account = null)
    {
        ArgumentNullException.ThrowIfNull(character);
        var owner = account ?? TestData.Account(
            usernameNormalized: $"owner-{character.AccountId:N}",
            id: character.AccountId);

        await using var store = CreateStore();
        var existing = await store.Accounts.GetAsync(owner.Id).ConfigureAwait(false);
        if (existing.IsFailure)
        {
            await store.Accounts.CreateAsync(owner).ConfigureAwait(false);
        }

        var result = await store.Characters.CreateAsync(character).ConfigureAwait(false);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Message : null);
    }

    /// <summary>Seeds two characters and their account for party tests.</summary>
    /// <param name="leaderId">The leader identity.</param>
    /// <param name="memberId">The member identity.</param>
    /// <returns>A task that completes when the rows are stored.</returns>
    public async Task SeedTwoCharactersAsync(Guid leaderId, Guid memberId)
    {
        var account = TestData.Account(
            usernameNormalized: $"party-{leaderId:N}",
            id: Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"));
        await SeedAsync(
            TestData.Character(id: leaderId, accountId: account.Id, nameNormalized: "leader", nameDisplay: "Leader"),
            account).ConfigureAwait(false);
        await SeedAsync(
            TestData.Character(id: memberId, accountId: account.Id, nameNormalized: "member", nameDisplay: "Member"),
            account).ConfigureAwait(false);
    }

    /// <summary>Seeds a content revision row directly, bypassing the promotion workflow.</summary>
    /// <param name="revision">The revision to store.</param>
    /// <returns>A task that completes when the row is stored.</returns>
    public async Task SeedAsync(ContentRevisionRecord revision)
    {
        ArgumentNullException.ThrowIfNull(revision);
        await using var context = CreateDbContext();
        context.ContentRevisions.Add(new ContentRevisionEntity
        {
            Id = revision.Id,
            ParentId = revision.ParentId,
            Status = revision.Status,
            SchemaHash = revision.SchemaHash.ToHex(),
            ManifestHash = revision.ManifestHash.ToHex(),
            BundleUri = revision.BundleUri,
            CreatedBy = revision.CreatedBy,
            CreatedAt = revision.CreatedAt,
            PromotedAt = revision.PromotedAt,
        });
        await context.SaveChangesAsync().ConfigureAwait(false);
    }
}

/// <summary>
/// A temporary SQLite database file with the checked-in migrations applied.
/// </summary>
/// <remarks>
/// Each test gets its own file, so the suite never shares durable state between tests. The file is
/// removed on disposal; a test that needs a restart simply opens a new store over the same file.
/// </remarks>
internal sealed class SqliteTestDatabase : ProviderTestDatabase, IAsyncDisposable
{
    private const string PoolingDisabled = "Pooling=False";

    private SqliteTestDatabase(string path)
    {
        Path = path;
    }

    /// <summary>The database file path.</summary>
    public string Path { get; }

    /// <inheritdoc />
    public override string ConnectionString => $"Data Source={Path};{PoolingDisabled}";

    /// <summary>Creates a migrated temporary database.</summary>
    /// <returns>The database, which the caller disposes.</returns>
    public static async Task<SqliteTestDatabase> CreateAsync()
    {
        var database = CreateEmpty();
        await database.MigrateAsync().ConfigureAwait(false);
        return database;
    }

    /// <summary>Creates a temporary database file without any schema.</summary>
    /// <returns>The empty database, which the caller disposes.</returns>
    public static SqliteTestDatabase CreateEmpty()
    {
        var directory = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "crybits-persistence-tests");
        Directory.CreateDirectory(directory);
        var path = System.IO.Path.Combine(directory, $"{Guid.NewGuid():N}.db");
        return new SqliteTestDatabase(path);
    }

    /// <inheritdoc />
    public override EfPersistenceStore CreateStore() => EfPersistenceStore.CreateSqlite(ConnectionString);

    /// <summary>Creates a typed SQLite context over this database.</summary>
    /// <returns>A new context the caller disposes.</returns>
    public SqliteCryBitsDbContext CreateContext() => new(ConnectionString);

    /// <inheritdoc />
    public override CryBitsDbContext CreateDbContext() => CreateContext();

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        TryDelete(Path);
        return ValueTask.CompletedTask;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            File.Delete(path + "-wal");
            File.Delete(path + "-shm");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A leaked handle on a temporary file must not fail a test run.
        }
    }
}

/// <summary>
/// The content revision identities used by the provider tests.
/// </summary>
internal static class ProviderTestData
{
    /// <summary>The first revision identity.</summary>
    public static readonly ContentRevision RevisionA =
        new(Guid.Parse("c0000000-0000-0000-0000-000000000001"));

    /// <summary>The second revision identity.</summary>
    public static readonly ContentRevision RevisionB =
        new(Guid.Parse("c0000000-0000-0000-0000-000000000002"));

    /// <summary>The content schema hash.</summary>
    public static readonly ContentHash SchemaHash = ContentHash.FromUtf8("schema-v1");

    /// <summary>The content manifest hash.</summary>
    public static readonly ContentHash ManifestHash = ContentHash.FromUtf8("manifest-v1");

    /// <summary>Creates a revision record in the requested status.</summary>
    /// <param name="revision">The revision identity.</param>
    /// <param name="status">The status name.</param>
    /// <param name="createdAt">When the revision was created, or <see langword="null"/> for the fixture time.</param>
    /// <param name="parentId">The parent revision, or <see langword="null"/>.</param>
    /// <returns>The revision record.</returns>
    public static ContentRevisionRecord Revision(
        ContentRevision revision,
        string status = ContentRevisionStatus.Validated,
        DateTimeOffset? createdAt = null,
        Guid? parentId = null)
    {
        var created = createdAt ?? TestData.Created;
        return new ContentRevisionRecord(
            revision.Value,
            parentId,
            status,
            SchemaHash,
            ManifestHash,
            $"store://content/{revision.Value:N}",
            TestData.AccountId,
            created,
            status is ContentRevisionStatus.Live or ContentRevisionStatus.Archived or ContentRevisionStatus.Published
                ? created.AddMinutes(1)
                : null);
    }

    /// <summary>Creates a character state with a full inventory, equipment set, and hotbar.</summary>
    /// <param name="partyId">The durable party, or <see langword="null"/>.</param>
    /// <returns>The character state.</returns>
    public static CharacterState RichState(Guid? partyId = null) =>
        TestData.State(
            partyId: partyId,
            inventory:
            [
                new InventorySlotState(0, TestData.ItemId, 5),
                new InventorySlotState(
                    7,
                    new ContentId<ItemDefinition>(Guid.Parse("88888888-0000-0000-0000-000000000002")),
                    1),
                new InventorySlotState(29, ContentId<ItemDefinition>.Empty, 0),
            ],
            equipment:
            [
                new EquipmentSlotState(EquipmentSlot.Weapon, TestData.ItemId),
                new EquipmentSlotState(
                    EquipmentSlot.Accessory,
                    new ContentId<ItemDefinition>(Guid.Parse("88888888-0000-0000-0000-000000000003"))),
            ],
            hotbar:
            [
                new HotbarSlotState(0, TestData.ItemId),
                new HotbarSlotState(
                    9,
                    new ContentId<ItemDefinition>(Guid.Parse("88888888-0000-0000-0000-000000000004"))),
            ],
            quests:
            [
                new QuestSlotState(
                    0,
                    new ContentId<QuestDefinition>(Guid.Parse("99999999-0000-0000-0000-000000000001")),
                    2,
                    1,
                    0,
                    0,
                    Done: false),
                new QuestSlotState(
                    3,
                    new ContentId<QuestDefinition>(Guid.Parse("99999999-0000-0000-0000-000000000002")),
                    0,
                    0,
                    0,
                    0,
                    Done: true),
            ],
            lookId: Guid.Parse("bbbbbbbb-0000-0000-0000-000000000001"));
}
