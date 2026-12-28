using CryBits.Persistence.EntityFrameworkCore.Repositories;
using CryBits.Persistence.EntityFrameworkCore.Transactions;
using CryBits.Persistence.Outbox;
using CryBits.Persistence.Repositories;
using CryBits.Persistence.Transactions;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore;

/// <summary>
/// One provider scope: a context, its repositories, and a unit of work that share a transaction.
/// </summary>
/// <remarks>
/// <para>
/// Repositories are only meaningful inside a store: they borrow the store's context, so a unit of work
/// and its repositories see the same open transaction. Create one store per scope of work (a request, a
/// worker operation, or a test) and dispose it; never share one store between threads.
/// </para>
/// <para>
/// Repository calls execute immediately; they do not stage work for a later flush. Call
/// <see cref="IUnitOfWork.BeginTransactionAsync"/> when two repository writes must be atomic (a trade
/// commit with its outbox message), then commit the returned transaction.
/// </para>
/// <para>
/// This type is the composition seam. No EF Core type appears in its public shape, so server code can
/// hold a store without depending on the provider.
/// </para>
/// </remarks>
public sealed class EfPersistenceStore : IAsyncDisposable
{
    private readonly CryBitsDbContext _context;
    private bool _isDisposed;

    /// <summary>Creates a store over an existing context.</summary>
    /// <param name="context">The context that owns the provider connection.</param>
    /// <param name="timeProvider">The clock retry eligibility is judged against, or <see langword="null"/> for the system clock.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
    public EfPersistenceStore(CryBitsDbContext context, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        var clock = timeProvider ?? TimeProvider.System;
        Accounts = new EfAccountRepository(context);
        StaffRoles = new EfStaffRoleRepository(context);
        Characters = new EfCharacterRepository(context);
        Bans = new EfBanRepository(context);
        AdminAudit = new EfAdminAuditRepository(context);
        ContentRevisions = new EfContentRevisionRepository(context);
        Outbox = new EfOutboxRepository(context, clock);
        History = new EfItemHistoryRepository(context);
        WorldVariables = new EfWorldVariableRepository(context);
        Banks = new EfBankRepository(context);
        UnitOfWork = new EfUnitOfWork(context);
    }

    /// <summary>The account repository of this scope.</summary>
    public IAccountRepository Accounts { get; }

    /// <summary>The staff role assignment repository of this scope.</summary>
    public IStaffRoleRepository StaffRoles { get; }

    /// <summary>The character repository of this scope.</summary>
    public ICharacterRepository Characters { get; }

    /// <summary>The ban repository of this scope.</summary>
    public IBanRepository Bans { get; }

    /// <summary>The administrative audit repository of this scope.</summary>
    public IAdminAuditRepository AdminAudit { get; }

    /// <summary>The content revision repository of this scope.</summary>
    public IContentRevisionRepository ContentRevisions { get; }

    /// <summary>The transactional outbox of this scope.</summary>
    public IOutboxRepository Outbox { get; }

    /// <summary>The append-only item and money history of this scope.</summary>
    public IItemHistoryRepository History { get; }

    /// <summary>The durable world-scope variables repository of this scope.</summary>
    public IWorldVariableRepository WorldVariables { get; }

    /// <summary>What banks hold.</summary>
    public IBankRepository Banks { get; }

    /// <summary>The unit of work of this scope.</summary>
    public IUnitOfWork UnitOfWork { get; }

    /// <summary>The provider this store was built for.</summary>
    public PersistenceProvider Provider => _context.Provider;

    /// <summary>The context of this scope, for provider-internal maintenance.</summary>
    internal CryBitsDbContext Context => _context;

    /// <summary>Creates a store for a provider and connection string.</summary>
    /// <param name="provider">The provider to use.</param>
    /// <param name="connectionString">The provider connection string.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <returns>A new store that owns its context.</returns>
    public static EfPersistenceStore Create(
        PersistenceProvider provider,
        string connectionString,
        TimeProvider? timeProvider = null) =>
        provider switch
        {
            PersistenceProvider.Postgres => new EfPersistenceStore(
                new PostgresCryBitsDbContext(connectionString),
                timeProvider),
            PersistenceProvider.Sqlite => new EfPersistenceStore(
                new SqliteCryBitsDbContext(connectionString),
                timeProvider),
            _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Unknown provider."),
        };

    /// <summary>Creates a PostgreSQL store.</summary>
    /// <param name="connectionString">The PostgreSQL connection string.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <returns>A new store that owns its context.</returns>
    public static EfPersistenceStore CreatePostgres(
        string connectionString,
        TimeProvider? timeProvider = null) =>
        new(new PostgresCryBitsDbContext(connectionString), timeProvider);

    /// <summary>Creates a SQLite store.</summary>
    /// <param name="connectionString">The SQLite connection string.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <returns>A new store that owns its context.</returns>
    public static EfPersistenceStore CreateSqlite(
        string connectionString,
        TimeProvider? timeProvider = null) =>
        new(new SqliteCryBitsDbContext(connectionString), timeProvider);

    /// <summary>Releases the context and its connection.</summary>
    /// <returns>A task that completes when the context is disposed.</returns>
    public async ValueTask DisposeAsync()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        await _context.DisposeAsync().ConfigureAwait(false);
    }
}
