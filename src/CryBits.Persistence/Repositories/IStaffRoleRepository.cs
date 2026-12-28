using CryBits.Core.Results;
using CryBits.Persistence.Models;
using System.Collections.Immutable;

namespace CryBits.Persistence.Repositories;

/// <summary>Durable access to the staff role of each account.</summary>
/// <remarks>
/// Every member is asynchronous and cancellation-aware and runs off the simulation tick thread. A role
/// assignment is replaced when the same account is assigned again, so one account holds at most one role.
/// </remarks>
public interface IStaffRoleRepository
{
    /// <summary>Reads the staff role assigned to an account.</summary>
    /// <param name="accountId">The account identity.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The assignment, or <c>persistence.not_found</c> when the account has none.</returns>
    Task<Result<StaffRoleAssignmentRecord>> GetAsync(
        Guid accountId,
        CancellationToken cancellationToken = default);

    /// <summary>Lists every staff role assignment in deterministic account order.</summary>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The assignments.</returns>
    Task<Result<ImmutableArray<StaffRoleAssignmentRecord>>> ListAsync(
        CancellationToken cancellationToken = default);

    /// <summary>Assigns or replaces the staff role of an account.</summary>
    /// <param name="assignment">The assignment to store.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The stored assignment, or a stable persistence failure.</returns>
    Task<Result<StaffRoleAssignmentRecord>> AssignAsync(
        StaffRoleAssignmentRecord assignment,
        CancellationToken cancellationToken = default);

    /// <summary>Revokes the staff role of an account.</summary>
    /// <param name="accountId">The account identity.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>Success, or <c>persistence.not_found</c> when the account holds no role.</returns>
    Task<Result> RevokeAsync(
        Guid accountId,
        CancellationToken cancellationToken = default);
}
