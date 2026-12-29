using System.Collections.Immutable;
using CryBits.Core.Results;
using CryBits.Persistence.Records;
using CryBits.Persistence.Repositories;

namespace CryBits.Persistence.Tests.Repositories.Fakes;

/// <summary>An in-memory character repository with the same version and uniqueness rules as a provider.</summary>
internal sealed class InMemoryCharacterRepository : ICharacterRepository
{
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, CharacterRecord> _characters = [];
    private readonly Dictionary<string, Guid> _names = [with(StringComparer.Ordinal)];

    /// <inheritdoc />
    public Task<Result<CharacterRecord>> GetAsync(Guid characterId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult(
                _characters.TryGetValue(characterId, out var character)
                    ? Result<CharacterRecord>.Ok(character)
                    : Result<CharacterRecord>.Fail(
                        PersistenceErrors.NotFoundError($"No character has identity '{characterId}'.")
                    )
            );
        }
    }

    /// <inheritdoc />
    public Task<Result<ImmutableArray<CharacterRecord>>> ListByAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            var characters = _characters
                .Values.Where(character => character.AccountId == accountId)
                .OrderBy(character => character.NameNormalized, StringComparer.Ordinal)
                .ToImmutableArray();

            return Task.FromResult(Result<ImmutableArray<CharacterRecord>>.Ok(characters));
        }
    }

    /// <inheritdoc />
    public Task<Result<CharacterRecord>> CreateAsync(
        CharacterRecord character,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(character);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_characters.ContainsKey(character.Id) || _names.ContainsKey(character.NameNormalized))
            {
                return Task.FromResult(Duplicate(character.NameNormalized));
            }

            _characters.Add(character.Id, character);
            _names.Add(character.NameNormalized, character.Id);
            return Task.FromResult(Result<CharacterRecord>.Ok(character));
        }
    }

    /// <inheritdoc />
    public Task<Result<CharacterRecord>> UpdateAsync(
        CharacterRecord record,
        long expectedVersion,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(record);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (expectedVersion < 0 || record.Version != expectedVersion)
            {
                return Task.FromResult(
                    Result<CharacterRecord>.Fail(
                        PersistenceErrors.InvalidStateError("The character version must equal the expected version.")
                    )
                );
            }

            if (!_characters.TryGetValue(record.Id, out var current))
            {
                return Task.FromResult(
                    Result<CharacterRecord>.Fail(
                        PersistenceErrors.NotFoundError($"No character has identity '{record.Id}'.")
                    )
                );
            }

            if (_names.TryGetValue(record.NameNormalized, out var holder) && holder != record.Id)
            {
                return Task.FromResult(Duplicate(record.NameNormalized));
            }

            if (current.Version != expectedVersion)
            {
                return Task.FromResult(
                    Result<CharacterRecord>.Fail(
                        PersistenceErrors.ConflictError(
                            $"Character '{record.Id}' is at version {current.Version}, not {expectedVersion}."
                        )
                    )
                );
            }

            var updated = record with { Version = checked(expectedVersion + 1) };
            _names.Remove(current.NameNormalized);
            _names.Add(updated.NameNormalized, updated.Id);
            _characters[updated.Id] = updated;
            return Task.FromResult(Result<CharacterRecord>.Ok(updated));
        }
    }

    /// <inheritdoc />
    public Task<Result> DeleteAsync(Guid characterId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_characters.Remove(characterId, out var character))
            {
                return Task.FromResult(
                    Result.Fail(PersistenceErrors.NotFoundError($"No character has identity '{characterId}'."))
                );
            }

            _names.Remove(character.NameNormalized);
            return Task.FromResult(Result.Ok());
        }
    }

    private static Result<CharacterRecord> Duplicate(string nameNormalized) =>
        Result<CharacterRecord>.Fail(
            PersistenceErrors.DuplicateError($"Character name '{nameNormalized}' is already taken.")
        );
}
