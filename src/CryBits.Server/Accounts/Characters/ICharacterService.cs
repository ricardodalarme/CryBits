using System.Collections.Immutable;
using CryBits.Core.Results;
using CryBits.Persistence.Records;
using CryBits.Server.Saving;

namespace CryBits.Server.Accounts.Characters;

/// <summary>
/// The server-side character lifecycle.
/// </summary>
/// <remarks>
/// Every member is asynchronous and off-tick. A selection loads the durable record, restores the party,
/// and produces the single validated spawn request that the session holds until drain.
/// </remarks>
public interface ICharacterService
{
    /// <summary>Lists the characters owned by an account.</summary>
    /// <param name="accountId">The authenticated account.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The selection list, ordered by normalized name.</returns>
    Task<Result<ImmutableArray<CharacterListEntry>>> ListAsync(
        Guid accountId,
        CancellationToken cancellationToken = default
    );

    /// <summary>Creates a character for an account.</summary>
    /// <param name="accountId">The authenticated account.</param>
    /// <param name="request">The starting values.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The stored record, or a stable failure.</returns>
    Task<Result<CharacterRecord>> CreateAsync(
        Guid accountId,
        CreateCharacterRequest request,
        CancellationToken cancellationToken = default
    );

    /// <summary>Deletes one of the account's characters. There is no undo.</summary>
    /// <param name="accountId">The authenticated account.</param>
    /// <param name="characterId">The character to delete.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>Success, or a stable failure.</returns>
    Task<Result> DeleteAsync(Guid accountId, Guid characterId, CancellationToken cancellationToken = default);

    /// <summary>Selects and loads a character.</summary>
    /// <param name="accountId">The authenticated account.</param>
    /// <param name="characterId">The chosen character.</param>
    /// <param name="accessLevel">The account access level copied into the player profile.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The validated spawn request, or a stable failure.</returns>
    Task<Result<CharacterSpawnRequest>> SelectAsync(
        Guid accountId,
        Guid characterId,
        byte accessLevel,
        CancellationToken cancellationToken = default
    );

    /// <summary>Saves a character snapshot during drain.</summary>
    /// <param name="snapshot">The runtime snapshot.</param>
    /// <param name="cancellationToken">Cancels the database call.</param>
    /// <returns>The stored record at its next version, or a stable failure.</returns>
    Task<Result<CharacterRecord>> SaveAsync(SessionCharacter snapshot, CancellationToken cancellationToken = default);
}
