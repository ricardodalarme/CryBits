using System.Collections.Immutable;
using System.Globalization;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Persistence;
using CryBits.Persistence.Models;
using CryBits.Server.Persistence;

namespace CryBits.Server.Characters;

/// <summary>
/// The default character lifecycle over durable repositories.
/// </summary>
/// <remarks>
/// Every database call opens its own scope and runs on the calling thread's async continuation. The
/// tick thread never calls this service; a session actor invokes it at an off-tick boundary.
/// </remarks>
public sealed class CharacterService : ICharacterService
{
    private readonly IPersistenceStoreFactory _storeFactory;
    private readonly IPartyService _parties;
    private readonly TimeProvider _timeProvider;

    /// <summary>Creates the service.</summary>
    /// <param name="storeFactory">The persistence scope factory.</param>
    /// <param name="parties">The party membership service.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public CharacterService(
        IPersistenceStoreFactory storeFactory,
        IPartyService parties,
        TimeProvider? timeProvider = null)
    {
        _storeFactory = storeFactory ?? throw new ArgumentNullException(nameof(storeFactory));
        _parties = parties ?? throw new ArgumentNullException(nameof(parties));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<Result<ImmutableArray<CharacterListEntry>>> ListAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        if (accountId == Guid.Empty)
        {
            return Result<ImmutableArray<CharacterListEntry>>.Fail(
                CharacterErrors.NotFoundError("An account identity must not be empty."));
        }

        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var records = await scope.Characters.ListByAccountAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (records.IsFailure)
        {
            return Result<ImmutableArray<CharacterListEntry>>.Fail(
                CharacterErrors.PersistenceFailedError(records.Error));
        }

        var entries = ImmutableArray.CreateBuilder<CharacterListEntry>(records.Value.Length);
        foreach (var record in records.Value)
        {
            entries.Add(new CharacterListEntry(
                record.Id,
                record.NameDisplay,
                record.ClassId,
                record.State.Level));
        }

        return Result<ImmutableArray<CharacterListEntry>>.Ok(entries.MoveToImmutable());
    }

    /// <inheritdoc />
    public async Task<Result<CharacterRecord>> CreateAsync(
        Guid accountId,
        CreateCharacterRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (accountId == Guid.Empty)
        {
            return Result<CharacterRecord>.Fail(
                CharacterErrors.NotFoundError("An account identity must not be empty."));
        }

        var name = request.DisplayName?.Trim() ?? string.Empty;
        if (name.Length == 0 || name.Length > CharacterState.MaxDisplayNameLength)
        {
            return Result<CharacterRecord>.Fail(
                CharacterErrors.InvalidNameError(
                    $"A character name must be between 1 and {CharacterState.MaxDisplayNameLength} characters."));
        }

        if (request.ClassId.IsEmpty || request.Zone.IsEmpty || request.Map.IsEmpty || request.ContentRevision.IsEmpty)
        {
            return Result<CharacterRecord>.Fail(
                CharacterErrors.MissingStateError("class, zone, map, or content revision"));
        }

        if (request.Level < 1 || request.MaxHp <= 0 || request.MaxMp < 0)
        {
            return Result<CharacterRecord>.Fail(
                CharacterErrors.MissingStateError("level or vitals"));
        }

        var now = _timeProvider.GetUtcNow();
        var state = new CharacterState(
            CharacterState.CurrentSchemaVersion,
            request.Zone,
            request.Map,
            request.Tile,
            request.World,
            request.Facing,
            request.ClassId,
            name,
            request.Level,
            0,
            0,
            StatBlock.Zero,
            new Vitals(request.MaxHp, request.MaxMp, request.MaxHp, request.MaxMp),
            ImmutableArray<InventorySlotState>.Empty,
            ImmutableArray<EquipmentSlotState>.Empty,
            ImmutableArray<HotbarSlotState>.Empty,
            null,
            0,
            now);

        var record = new CharacterRecord(
            Guid.CreateVersion7(),
            accountId,
            NormalizeName(name),
            name,
            request.ClassId,
            state,
            CharacterState.CurrentSchemaVersion,
            request.ContentRevision,
            0,
            now,
            now,
            null);

        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var stored = await scope.Characters.CreateAsync(record, cancellationToken).ConfigureAwait(false);
        return stored.IsSuccess
            ? Result<CharacterRecord>.Ok(stored.Value)
            : Result<CharacterRecord>.Fail(MapCreateError(stored.Error));
    }

    /// <inheritdoc />
    public async Task<Result<CharacterSpawnRequest>> SelectAsync(
        Guid accountId,
        Guid characterId,
        byte accessLevel,
        CancellationToken cancellationToken = default)
    {
        if (accountId == Guid.Empty || characterId == Guid.Empty)
        {
            return Result<CharacterSpawnRequest>.Fail(
                CharacterErrors.NotFoundError("An account and character identity are required."));
        }

        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var loaded = await scope.Characters.GetAsync(characterId, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result<CharacterSpawnRequest>.Fail(MapPersistenceError(loaded.Error));
        }

        var record = loaded.Value;
        if (record.AccountId != accountId)
        {
            return Result<CharacterSpawnRequest>.Fail(
                CharacterErrors.NotOwnedError("The character does not belong to the authenticated account."));
        }

        var party = await _parties.GetPartyAsync(characterId, cancellationToken).ConfigureAwait(false);
        if (party.IsFailure)
        {
            return Result<CharacterSpawnRequest>.Fail(
                CharacterErrors.PersistenceFailedError(party.Error));
        }

        if (party.Value is not null)
        {
            record = record.WithParty(party.Value);
        }

        // A character's durable identity is also its stable world entity key: a reconnect and every party
        // member use the same key, so the world-scoped party aggregate and the character binding agree
        // across sessions instead of minting a fresh key per login.
        return CharacterStateMapper.ToSpawn(record, new EntityKey(record.Id), accessLevel, party.Value);
    }

    /// <inheritdoc />
    public async Task<Result<CharacterRecord>> SaveAsync(
        CharacterSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var validation = CharacterStateMapper.Validate(snapshot.Record);
        if (validation.IsFailure)
        {
            return Result<CharacterRecord>.Fail(validation.Error);
        }

        var now = _timeProvider.GetUtcNow();
        var updated = snapshot.Record.WithState(
            snapshot.State,
            snapshot.Record.ContentRevision,
            now,
            now);

        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var stored = await scope.Characters
            .UpdateAsync(updated, snapshot.Version, cancellationToken)
            .ConfigureAwait(false);
        return stored.IsSuccess
            ? Result<CharacterRecord>.Ok(stored.Value)
            : Result<CharacterRecord>.Fail(MapPersistenceError(stored.Error));
    }

    private static string NormalizeName(string name) => name.Trim().ToUpper(CultureInfo.InvariantCulture);

    private static Error MapCreateError(Error error) =>
        error.Code == PersistenceErrors.Duplicate
            ? CharacterErrors.InvalidNameError("A character with that name already exists.")
            : MapPersistenceError(error);

    private static Error MapPersistenceError(Error error) =>
        error.Code == PersistenceErrors.NotFound
            ? CharacterErrors.NotFoundError("The character does not exist.")
            : CharacterErrors.PersistenceFailedError(error);
}
