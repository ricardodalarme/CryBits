using CryBits.Persistence.EntityFrameworkCore.Entities;
using CryBits.Persistence.EntityFrameworkCore.Model;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore;

/// <summary>
/// The shared EF Core context of the durable CryBits model.
/// </summary>
/// <remarks>
/// <para>
/// This type and everything under <see cref="Entities"/> are the only EF Core surface in the engine:
/// server code depends on the W6-A contracts, never on this context. A composition root owns the
/// lifetime and hands repositories out of an <see cref="EfPersistenceStore"/>.
/// </para>
/// <para>
/// Repository reads are untracked because they return immutable records and write through
/// version-guarded commands; tracking would only add stale state to a long-lived unit of work.
/// </para>
/// </remarks>
public abstract class CryBitsDbContext : DbContext
{
    /// <summary>Creates the context over provider options.</summary>
    /// <param name="options">The provider options.</param>
    protected CryBitsDbContext(DbContextOptions options)
        : base(options) { }

    /// <summary>The durable accounts.</summary>
    public DbSet<AccountEntity> Accounts => Set<AccountEntity>();

    /// <summary>The durable staff role of each account.</summary>
    public DbSet<StaffRoleAssignmentEntity> StaffRoleAssignments => Set<StaffRoleAssignmentEntity>();

    /// <summary>The durable characters and their state documents.</summary>
    public DbSet<CharacterEntity> Characters => Set<CharacterEntity>();

    /// <summary>The durable bans.</summary>
    public DbSet<BanEntity> Bans => Set<BanEntity>();

    /// <summary>The durable administrative audit trail.</summary>
    public DbSet<AdminAuditEntity> AdminAudit => Set<AdminAuditEntity>();

    /// <summary>The durable content revision history.</summary>
    public DbSet<ContentRevisionEntity> ContentRevisions => Set<ContentRevisionEntity>();

    /// <summary>The durable transactional outbox.</summary>
    public DbSet<OutboxMessageEntity> OutboxMessages => Set<OutboxMessageEntity>();

    /// <summary>The append-only item and money history ledger.</summary>
    public DbSet<ItemHistoryEntity> ItemHistory => Set<ItemHistoryEntity>();

    /// <summary>The durable world-scope variables.</summary>
    public DbSet<WorldVariableStateEntity> WorldVariables => Set<WorldVariableStateEntity>();

    /// <summary>What banks hold.</summary>
    public DbSet<BankEntity> Banks => Set<BankEntity>();

    /// <summary>The provider this context was built for.</summary>
    public abstract PersistenceProvider Provider { get; }

    /// <inheritdoc />
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);

        if (Provider == PersistenceProvider.Sqlite)
        {
            configurationBuilder.Properties<DateTimeOffset>().HaveConversion<Infrastructure.UtcTicksConverter>();
            configurationBuilder
                .Properties<DateTimeOffset?>()
                .HaveConversion<Infrastructure.NullableUtcTicksConverter>();
        }
    }

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        CryBitsModel.Configure(modelBuilder, Provider);
    }
}
