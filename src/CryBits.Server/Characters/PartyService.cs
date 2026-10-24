using CryBits.Core.Results;
using CryBits.Persistence;
using CryBits.Persistence.Models;
using CryBits.Server.Persistence;

namespace CryBits.Server.Characters;

/// <summary>
/// The default party membership service over the durable repository contracts.
/// </summary>
/// <remarks>
/// Each operation opens its own persistence scope, so a slow party query never holds a connection open
/// for the tick loop and two sessions cannot share a repository.
/// </remarks>
public sealed class PartyService : IPartyService
{
    private readonly IPersistenceStoreFactory _storeFactory;

    /// <summary>Creates the service.</summary>
    /// <param name="storeFactory">The persistence scope factory.</param>
    /// <exception cref="ArgumentNullException"><paramref name="storeFactory"/> is <see langword="null"/>.</exception>
    public PartyService(IPersistenceStoreFactory storeFactory)
    {
        _storeFactory = storeFactory ?? throw new ArgumentNullException(nameof(storeFactory));
    }

    /// <inheritdoc />
    public async Task<Result<PartyRecord?>> GetPartyAsync(
        Guid characterId,
        CancellationToken cancellationToken = default)
    {
        if (characterId == Guid.Empty)
        {
            return Result<PartyRecord?>.Fail(
                PersistenceErrors.InvalidStateError("A character identity must not be empty."));
        }

        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var result = await scope.Parties.GetByCharacterAsync(characterId, cancellationToken).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            return Result<PartyRecord?>.Ok(result.Value);
        }

        return result.Error.Code == PersistenceErrors.NotFound
            ? Result<PartyRecord?>.Ok(null)
            : Result<PartyRecord?>.Fail(result.Error);
    }

    /// <inheritdoc />
    public async Task<Result> LeaveAsync(
        Guid characterId,
        CancellationToken cancellationToken = default)
    {
        if (characterId == Guid.Empty)
        {
            return Result.Fail(
                PersistenceErrors.InvalidStateError("A character identity must not be empty."));
        }

        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var party = await scope.Parties.GetByCharacterAsync(characterId, cancellationToken).ConfigureAwait(false);
        if (party.IsFailure)
        {
            return party.Error.Code == PersistenceErrors.NotFound
                ? Result.Ok()
                : Result.Fail(party.Error);
        }

        if (party.Value.IsLeader(characterId))
        {
            // Leadership transfer belongs to the party domain package (W4-J). Until then the departing
            // leader keeps the party intact rather than deleting another player's roster.
            return Result.Ok();
        }

        var removal = await scope.Parties
            .RemoveMemberAsync(party.Value.Id, characterId, cancellationToken)
            .ConfigureAwait(false);
        return removal.IsSuccess || removal.Error.Code == PersistenceErrors.NotFound
            ? Result.Ok()
            : Result.Fail(removal.Error);
    }
}
