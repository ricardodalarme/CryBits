using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Entities;
using CryBits.Persistence.EntityFrameworkCore.Mapping;
using CryBits.Persistence.Models;
using CryBits.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.Repositories;

/// <summary>
/// The EF Core implementation of <see cref="IPartyRepository"/>.
/// </summary>
/// <remarks>
/// <para>
/// Membership lives in its own table with a unique index on the character, so "one party per character"
/// is a storage invariant rather than a convention. Leadership is a foreign key, so a party can never
/// reference a character that does not exist.
/// </para>
/// <para>
/// A membership change is one unit of work: the party version advances only when the membership row was
/// written, and a unique violation rolls the change back. Two concurrent joins cannot both succeed
/// because the version-guarded header update lets only the first writer through.
/// </para>
/// </remarks>
public sealed class EfPartyRepository : IPartyRepository
{
    private readonly CryBitsDbContext _context;

    /// <summary>Creates the repository over a provider scope.</summary>
    /// <param name="context">The context owned by the same unit of work.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
    public EfPartyRepository(CryBitsDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public async Task<Result<PartyRecord>> GetByCharacterAsync(
        Guid characterId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var partyId = await _context.PartyMembers
                .AsNoTracking()
                .Where(member => member.CharacterId == characterId)
                .Select(member => (Guid?)member.PartyId)
                .SingleOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            if (partyId is null)
            {
                return Result<PartyRecord>.Fail(
                    PersistenceErrors.NotFoundError(
                        $"Character {characterId} is not a member of any party."));
            }

            return await ReadAsync(partyId.Value, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result<PartyRecord>.Fail(
                Infrastructure.StorageErrors.Map(exception, "Reading a character's party"));
        }
    }

    /// <inheritdoc />
    public async Task<Result<PartyRecord>> CreateAsync(
        PartyRecord party,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(party);

        try
        {
            return await RunAtomicallyAsync(
                async token =>
                {
                    var entity = new PartyEntity
                    {
                        Id = party.Id,
                        LeaderCharacterId = party.LeaderCharacterId,
                        CreatedAt = party.CreatedAt.ToUniversalTime(),
                        Version = party.Version,
                    };

                    foreach (var member in party.MemberCharacterIds)
                    {
                        entity.Members.Add(new PartyMemberEntity
                        {
                            PartyId = party.Id,
                            CharacterId = member,
                        });
                    }

                    _context.Parties.Add(entity);
                    try
                    {
                        await _context.SaveChangesAsync(token).ConfigureAwait(false);
                    }
                    finally
                    {
                        _context.Entry(entity).State = EntityState.Detached;
                        foreach (var member in entity.Members)
                        {
                            _context.Entry(member).State = EntityState.Detached;
                        }
                    }

                    return await ReadAsync(party.Id, token).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result<PartyRecord>.Fail(
                Infrastructure.StorageErrors.Map(exception, "Creating a party"));
        }
    }

    /// <inheritdoc />
    public async Task<Result<PartyRecord>> AddMemberAsync(
        Guid partyId,
        Guid characterId,
        long expectedVersion,
        CancellationToken cancellationToken = default)
    {
        if (partyId == Guid.Empty || characterId == Guid.Empty)
        {
            return Result<PartyRecord>.Fail(
                PersistenceErrors.InvalidStateError("A party and member identity must not be empty."));
        }

        if (expectedVersion < 0)
        {
            return Result<PartyRecord>.Fail(
                PersistenceErrors.InvalidStateError("The expected party version must not be negative."));
        }

        try
        {
            return await RunAtomicallyAsync(
                async token =>
                {
                    var party = await _context.Parties
                        .AsNoTracking()
                        .SingleOrDefaultAsync(value => value.Id == partyId, token)
                        .ConfigureAwait(false);

                    if (party is null)
                    {
                        return Result<PartyRecord>.Fail(
                            PersistenceErrors.NotFoundError($"Party {partyId} does not exist."));
                    }

                    if (party.Version != expectedVersion)
                    {
                        return Result<PartyRecord>.Fail(
                            PersistenceErrors.ConflictError(
                                $"Party {partyId} is at version {party.Version}, not the expected {expectedVersion}."));
                    }

                    var membership = new PartyMemberEntity { PartyId = partyId, CharacterId = characterId };
                    _context.PartyMembers.Add(membership);
                    try
                    {
                        await _context.SaveChangesAsync(token).ConfigureAwait(false);
                    }
                    finally
                    {
                        _context.Entry(membership).State = EntityState.Detached;
                    }

                    var affected = await _context.Parties
                        .Where(value => value.Id == partyId && value.Version == expectedVersion)
                        .ExecuteUpdateAsync(
                            setters => setters.SetProperty(value => value.Version, expectedVersion + 1),
                            token)
                        .ConfigureAwait(false);

                    if (affected == 0)
                    {
                        return Result<PartyRecord>.Fail(
                            PersistenceErrors.ConflictError(
                                $"Party {partyId} was changed by another writer; reload it and retry."));
                    }

                    return await ReadAsync(partyId, token).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result<PartyRecord>.Fail(
                Infrastructure.StorageErrors.Map(exception, "Adding a party member"));
        }
    }

    /// <inheritdoc />
    public async Task<Result<PartyRecord>> RemoveMemberAsync(
        Guid partyId,
        Guid characterId,
        CancellationToken cancellationToken = default)
    {
        if (partyId == Guid.Empty || characterId == Guid.Empty)
        {
            return Result<PartyRecord>.Fail(
                PersistenceErrors.InvalidStateError("A party and member identity must not be empty."));
        }

        try
        {
            return await RunAtomicallyAsync(
                async token =>
                {
                    var party = await _context.Parties
                        .AsNoTracking()
                        .SingleOrDefaultAsync(value => value.Id == partyId, token)
                        .ConfigureAwait(false);

                    if (party is null)
                    {
                        return Result<PartyRecord>.Fail(
                            PersistenceErrors.NotFoundError($"Party {partyId} does not exist."));
                    }

                    if (party.LeaderCharacterId == characterId)
                    {
                        return Result<PartyRecord>.Fail(
                            PersistenceErrors.InvalidStateError(
                                "The party leader cannot be removed; transfer leadership or delete the party."));
                    }

                    var removed = await _context.PartyMembers
                        .Where(member => member.PartyId == partyId && member.CharacterId == characterId)
                        .ExecuteDeleteAsync(token)
                        .ConfigureAwait(false);

                    if (removed == 0)
                    {
                        return Result<PartyRecord>.Fail(
                            PersistenceErrors.NotFoundError(
                                $"Character {characterId} is not a member of party {partyId}."));
                    }

                    await _context.Parties
                        .Where(value => value.Id == partyId)
                        .ExecuteUpdateAsync(
                            setters => setters.SetProperty(value => value.Version, value => value.Version + 1),
                            token)
                        .ConfigureAwait(false);

                    return await ReadAsync(partyId, token).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result<PartyRecord>.Fail(
                Infrastructure.StorageErrors.Map(exception, "Removing a party member"));
        }
    }

    /// <inheritdoc />
    public async Task<Result> DeleteAsync(
        Guid partyId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var affected = await _context.Parties
                .Where(party => party.Id == partyId)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);

            return affected == 0
                ? Result.Fail(PersistenceErrors.NotFoundError($"Party {partyId} does not exist."))
                : Result.Ok();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result.Fail(
                Infrastructure.StorageErrors.Map(exception, "Deleting a party"));
        }
    }

    private async Task<Result<PartyRecord>> ReadAsync(Guid partyId, CancellationToken cancellationToken)
    {
        var party = await _context.Parties
            .AsNoTracking()
            .SingleOrDefaultAsync(value => value.Id == partyId, cancellationToken)
            .ConfigureAwait(false);

        if (party is null)
        {
            return Result<PartyRecord>.Fail(
                PersistenceErrors.NotFoundError($"Party {partyId} does not exist."));
        }

        var members = await _context.PartyMembers
            .AsNoTracking()
            .Where(member => member.PartyId == partyId)
            .Select(member => member.CharacterId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return Result<PartyRecord>.Ok(RecordMapping.ToRecord(party, members));
    }

    private async Task<Result<T>> RunAtomicallyAsync<T>(
        Func<CancellationToken, Task<Result<T>>> action,
        CancellationToken cancellationToken)
    {
        if (_context.Database.CurrentTransaction is not null)
        {
            return await action(cancellationToken).ConfigureAwait(false);
        }

        await using var transaction = await _context.Database
            .BeginTransactionAsync(cancellationToken)
            .ConfigureAwait(false);

        var result = await action(cancellationToken).ConfigureAwait(false);
        if (result.IsSuccess)
        {
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
        }

        return result;
    }
}
