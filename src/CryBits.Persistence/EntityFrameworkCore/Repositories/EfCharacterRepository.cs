using System.Collections.Immutable;
using CryBits.Core.Results;
using CryBits.Persistence.EntityFrameworkCore.Mapping;
using CryBits.Persistence.Models;
using CryBits.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;

namespace CryBits.Persistence.EntityFrameworkCore.Repositories;

/// <summary>
/// The EF Core implementation of <see cref="ICharacterRepository"/>.
/// </summary>
/// <remarks>
/// <para>
/// Reads are untracked and return the record a state document decodes to. The row and the document are
/// written together: a character save never advances the version without also replacing the document.
/// </para>
/// <para>
/// Updates are a single version-guarded <c>UPDATE</c>, so an uncommitted stale writer cannot overwrite a
/// newer document; it receives <c>persistence.conflict</c> and the stored row is untouched.
/// </para>
/// </remarks>
public sealed class EfCharacterRepository : ICharacterRepository
{
    private readonly CryBitsDbContext _context;

    /// <summary>Creates the repository over a provider scope.</summary>
    /// <param name="context">The context owned by the same unit of work.</param>
    /// <exception cref="ArgumentNullException"><paramref name="context"/> is <see langword="null"/>.</exception>
    public EfCharacterRepository(CryBitsDbContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
    }

    /// <inheritdoc />
    public async Task<Result<CharacterRecord>> GetAsync(Guid characterId, CancellationToken cancellationToken = default)
    {
        try
        {
            var entity = await _context
                .Characters.AsNoTracking()
                .SingleOrDefaultAsync(character => character.Id == characterId, cancellationToken)
                .ConfigureAwait(false);

            return entity is null
                ? Result<CharacterRecord>.Fail(
                    PersistenceErrors.NotFoundError($"Character {characterId} does not exist.")
                )
                : RecordMapping.ToRecord(entity);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result<CharacterRecord>.Fail(Infrastructure.StorageErrors.Map(exception, "Reading a character"));
        }
    }

    /// <inheritdoc />
    public async Task<Result<ImmutableArray<CharacterRecord>>> ListByAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var entities = await _context
                .Characters.AsNoTracking()
                .Where(character => character.AccountId == accountId)
                .OrderBy(character => character.NameNormalized)
                .ThenBy(character => character.Id)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var records = ImmutableArray.CreateBuilder<CharacterRecord>(entities.Count);
            foreach (var entity in entities)
            {
                var record = RecordMapping.ToRecord(entity);
                if (record.IsFailure)
                {
                    return Result<ImmutableArray<CharacterRecord>>.Fail(record.Error);
                }

                records.Add(record.Value);
            }

            return Result<ImmutableArray<CharacterRecord>>.Ok(records.ToImmutable());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result<ImmutableArray<CharacterRecord>>.Fail(
                Infrastructure.StorageErrors.Map(exception, "Listing an account's characters")
            );
        }
    }

    /// <inheritdoc />
    public async Task<Result<CharacterRecord>> CreateAsync(
        CharacterRecord character,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(character);

        var entity = RecordMapping.ToEntity(character);
        try
        {
            _context.Characters.Add(entity);
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            _context.Entry(entity).State = EntityState.Detached;
            return Result<CharacterRecord>.Ok(character);
        }
        catch (OperationCanceledException)
        {
            _context.Entry(entity).State = EntityState.Detached;
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            _context.Entry(entity).State = EntityState.Detached;
            return Result<CharacterRecord>.Fail(Infrastructure.StorageErrors.Map(exception, "Creating a character"));
        }
    }

    /// <inheritdoc />
    public async Task<Result<CharacterRecord>> UpdateAsync(
        CharacterRecord record,
        long expectedVersion,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(record);

        if (expectedVersion < 0 || record.Version != expectedVersion)
        {
            return Result<CharacterRecord>.Fail(
                PersistenceErrors.InvalidStateError(
                    $"Character {record.Id} carries version {record.Version} but the update expected {expectedVersion}."
                )
            );
        }

        var entity = RecordMapping.ToEntity(record);
        try
        {
            var affected = await _context
                .Characters.Where(stored => stored.Id == record.Id && stored.Version == expectedVersion)
                .ExecuteUpdateAsync(
                    setters =>
                        setters
                            .SetProperty(stored => stored.NameNormalized, entity.NameNormalized)
                            .SetProperty(stored => stored.NameDisplay, entity.NameDisplay)
                            .SetProperty(stored => stored.ClassId, entity.ClassId)
                            .SetProperty(stored => stored.ZoneId, entity.ZoneId)
                            .SetProperty(stored => stored.MapId, entity.MapId)
                            .SetProperty(stored => stored.WorldX, entity.WorldX)
                            .SetProperty(stored => stored.WorldY, entity.WorldY)
                            .SetProperty(stored => stored.Facing, entity.Facing)
                            .SetProperty(stored => stored.Floor, entity.Floor)
                            .SetProperty(stored => stored.Level, entity.Level)
                            .SetProperty(stored => stored.PlayedTicks, entity.PlayedTicks)
                            .SetProperty(stored => stored.GoodsJson, entity.GoodsJson)
                            .SetProperty(stored => stored.SectionsJson, entity.SectionsJson)
                            .SetProperty(stored => stored.ContentRevision, entity.ContentRevision)
                            .SetProperty(stored => stored.UpdatedAt, entity.UpdatedAt)
                            .SetProperty(stored => stored.LastSeenAt, entity.LastSeenAt)
                            .SetProperty(stored => stored.Version, expectedVersion + 1),
                    cancellationToken
                )
                .ConfigureAwait(false);

            if (affected == 0)
            {
                return await MissingOrConflictAsync(record.Id, cancellationToken).ConfigureAwait(false);
            }

            var stored = await _context
                .Characters.AsNoTracking()
                .SingleAsync(character => character.Id == record.Id, cancellationToken)
                .ConfigureAwait(false);
            return RecordMapping.ToRecord(stored);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result<CharacterRecord>.Fail(Infrastructure.StorageErrors.Map(exception, "Updating a character"));
        }
    }

    /// <inheritdoc />
    public async Task<Result> DeleteAsync(Guid characterId, CancellationToken cancellationToken = default)
    {
        try
        {
            var affected = await _context
                .Characters.Where(character => character.Id == characterId)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);

            // A crash in between leaves a row nobody can reach, never a character without its bank.
            var owner = BankRecord.CharacterOwner(characterId);
            await _context
                .Banks.Where(bank => bank.Owner == owner)
                .ExecuteDeleteAsync(cancellationToken)
                .ConfigureAwait(false);

            return affected == 0
                ? Result.Fail(PersistenceErrors.NotFoundError($"Character {characterId} does not exist."))
                : Result.Ok();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (Infrastructure.StorageErrors.IsStorageFailure(exception))
        {
            return Result.Fail(Infrastructure.StorageErrors.Map(exception, "Deleting a character"));
        }
    }

    private async Task<Result<CharacterRecord>> MissingOrConflictAsync(
        Guid characterId,
        CancellationToken cancellationToken
    )
    {
        var exists = await _context
            .Characters.AsNoTracking()
            .AnyAsync(character => character.Id == characterId, cancellationToken)
            .ConfigureAwait(false);

        return Result<CharacterRecord>.Fail(
            exists
                ? PersistenceErrors.ConflictError(
                    $"Character {characterId} was changed by another writer; reload it and retry."
                )
                : PersistenceErrors.NotFoundError($"Character {characterId} does not exist.")
        );
    }
}
