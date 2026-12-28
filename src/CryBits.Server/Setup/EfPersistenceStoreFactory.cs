using CryBits.Persistence.EntityFrameworkCore;
using CryBits.Server.Options;
using CryBits.Server.Saving;

namespace CryBits.Server.Setup;

/// <summary>
/// Opens EF Core persistence scopes for the server.
/// </summary>
/// <remarks>
/// A scope owns one <see cref="EfPersistenceStore"/> and therefore one context. It is never shared
/// between operations or threads, and the server layer only sees the provider-neutral interfaces.
/// </remarks>
public sealed class EfPersistenceStoreFactory : IPersistenceStoreFactory
{
    private readonly Func<EfPersistenceStore> _factory;

    /// <summary>Creates the factory.</summary>
    /// <param name="factory">Opens one store per scope.</param>
    /// <exception cref="ArgumentNullException"><paramref name="factory"/> is <see langword="null"/>.</exception>
    public EfPersistenceStoreFactory(Func<EfPersistenceStore> factory)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
    }

    /// <summary>Creates a factory over server options.</summary>
    /// <param name="options">The server options.</param>
    /// <returns>A factory for the configured provider and connection string.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public static EfPersistenceStoreFactory FromOptions(ServerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var provider =
            options.Persistence.Provider == ServerPersistenceProvider.Sqlite
                ? PersistenceProvider.Sqlite
                : PersistenceProvider.Postgres;
        var connectionString = options.ResolveConnectionString();
        return new EfPersistenceStoreFactory(() => EfPersistenceStore.Create(provider, connectionString));
    }

    /// <inheritdoc />
    public Task<IPersistenceScope> OpenScopeAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<IPersistenceScope>(new Scope(_factory()));
    }

    private sealed class Scope : IPersistenceScope
    {
        private readonly EfPersistenceStore _store;

        public Scope(EfPersistenceStore store)
        {
            _store = store;
        }

        public Persistence.Repositories.IAccountRepository Accounts => _store.Accounts;

        public Persistence.Repositories.IStaffRoleRepository StaffRoles => _store.StaffRoles;

        public Persistence.Repositories.ICharacterRepository Characters => _store.Characters;

        public Persistence.Repositories.IBanRepository Bans => _store.Bans;

        public Persistence.Repositories.IAdminAuditRepository AdminAudit => _store.AdminAudit;

        public Persistence.Repositories.IItemHistoryRepository History => _store.History;

        public Persistence.Repositories.IWorldVariableRepository WorldVariables => _store.WorldVariables;
        public Persistence.Repositories.IBankRepository Banks => _store.Banks;

        public Persistence.Transactions.IUnitOfWork UnitOfWork => _store.UnitOfWork;

        public ValueTask DisposeAsync() => _store.DisposeAsync();
    }
}
