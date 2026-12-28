using CryBits.Persistence.Repositories;
using CryBits.Persistence.Transactions;

namespace CryBits.Server.Saving;

/// <summary>
/// One database scope: its repositories and unit of work.
/// </summary>
/// <remarks>
/// A scope is not thread-safe and must not be shared between operations. Open one, use it, and dispose
/// it. Repositories run off the simulation tick; the server never opens a scope on the tick thread.
/// </remarks>
public interface IPersistenceScope : IAsyncDisposable
{
    /// <summary>The account repository.</summary>
    IAccountRepository Accounts { get; }

    /// <summary>The staff role assignment repository.</summary>
    IStaffRoleRepository StaffRoles { get; }

    /// <summary>The character repository.</summary>
    ICharacterRepository Characters { get; }

    /// <summary>The ban repository.</summary>
    IBanRepository Bans { get; }

    /// <summary>The administrative audit repository.</summary>
    IAdminAuditRepository AdminAudit { get; }

    /// <summary>The append-only item and money history ledger.</summary>
    IItemHistoryRepository History { get; }

    /// <summary>The durable world-scope variables repository.</summary>
    IWorldVariableRepository WorldVariables { get; }

    /// <summary>What banks hold.</summary>
    IBankRepository Banks { get; }

    /// <summary>The unit of work for atomic multi-record changes.</summary>
    IUnitOfWork UnitOfWork { get; }
}

/// <summary>
/// Opens isolated persistence scopes for server services.
/// </summary>
/// <remarks>
/// The factory is the server-side seam over the provider chosen by the composition root. It is safe to
/// share because it opens a new scope per operation.
/// </remarks>
public interface IPersistenceStoreFactory
{
    /// <summary>Opens a new scope.</summary>
    /// <param name="cancellationToken">Cancels opening the connection.</param>
    /// <returns>A caller-owned scope.</returns>
    Task<IPersistenceScope> OpenScopeAsync(CancellationToken cancellationToken = default);
}
