using CryBits.Core.Results;
using CryBits.Persistence.Models;

namespace CryBits.Persistence.Repositories;

/// <summary>Durable access to the administrative audit trail.</summary>
public interface IAdminAuditRepository
{
    /// <summary>Appends one audit record.</summary>
    /// <param name="record">The audit record.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>Success, or a stable persistence failure.</returns>
    Task<Result> RecordAsync(
        AdminAuditRecord record,
        CancellationToken cancellationToken = default);

    /// <summary>Reads the newest audit records in reverse chronological order.</summary>
    /// <param name="limit">The maximum number of records.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The newest records.</returns>
    Task<Result<System.Collections.Immutable.ImmutableArray<AdminAuditRecord>>> ListRecentAsync(
        int limit,
        CancellationToken cancellationToken = default);
}
