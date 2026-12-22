using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Persistence;
using CryBits.Persistence.Models;
using CryBits.Server.Auth;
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
    /// <summary>How many characters one account may own; the protocol lists this many.</summary>
    public const int MaxPerAccount = 8;

    private readonly IPersistenceStoreFactory _storeFactory;
    private readonly IPartyService _parties;
    private readonly TimeProvider _timeProvider;
    private readonly CharacterClaims _claims;
    private readonly ILiveItemCustodyLoad? _liveCustody;

    // One server owns the database, so counting and inserting under one lock keeps the cap.
    private readonly SemaphoreSlim _createGate = new(1, 1);

    /// <summary>Creates the service.</summary>
    /// <param name="storeFactory">The persistence scope factory.</param>
    /// <param name="parties">The party membership service.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <param name="claims">The registry of characters in use, shared with the sessions.</param>
    /// <param name="liveCustody">
    /// The load-time custody reconciliation that removes live ground stacks and consumes released ones,
    /// or <see langword="null"/> when the host keeps no durable item custody.
    /// </param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public CharacterService(
        IPersistenceStoreFactory storeFactory,
        IPartyService parties,
        TimeProvider? timeProvider = null,
        CharacterClaims? claims = null,
        ILiveItemCustodyLoad? liveCustody = null)
    {
        _storeFactory = storeFactory ?? throw new ArgumentNullException(nameof(storeFactory));
        _parties = parties ?? throw new ArgumentNullException(nameof(parties));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _claims = claims ?? new CharacterClaims();
        _liveCustody = liveCustody;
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
        if (!NameRules.IsValidCharacterName(name))
        {
            return Result<CharacterRecord>.Fail(
                CharacterErrors.InvalidNameError(
                    $"A character name must be {NameRules.MinNameLength} to {NameRules.MaxCharacterNameLength} letters, digits or spaces."));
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
            request.Inventory.IsDefault ? ImmutableArray<InventorySlotState>.Empty : request.Inventory,
            ImmutableArray<EquipmentSlotState>.Empty,
            ImmutableArray<HotbarSlotState>.Empty,
            ImmutableArray<QuestSlotState>.Empty,
            null,
            0,
            now);

        var record = new CharacterRecord(
            Guid.CreateVersion7(),
            accountId,
            NameRules.Normalize(name),
            name,
            request.ClassId,
            state,
            CharacterState.CurrentSchemaVersion,
            request.ContentRevision,
            0,
            now,
            now,
            null);

        await _createGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
            var owned = await scope.Characters.ListByAccountAsync(accountId, cancellationToken).ConfigureAwait(false);
            if (owned.IsFailure)
            {
                return Result<CharacterRecord>.Fail(CharacterErrors.PersistenceFailedError(owned.Error));
            }

            if (owned.Value.Length >= MaxPerAccount)
            {
                return Result<CharacterRecord>.Fail(CharacterErrors.TooManyError());
            }

            var stored = await scope.Characters.CreateAsync(record, cancellationToken).ConfigureAwait(false);
            return stored.IsSuccess
                ? Result<CharacterRecord>.Ok(stored.Value)
                : Result<CharacterRecord>.Fail(MapCreateError(stored.Error));
        }
        finally
        {
            _createGate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<Result> DeleteAsync(
        Guid accountId,
        Guid characterId,
        CancellationToken cancellationToken = default)
    {
        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var loaded = await scope.Characters.GetAsync(characterId, cancellationToken).ConfigureAwait(false);
        if (loaded.IsFailure)
        {
            return Result.Fail(MapPersistenceError(loaded.Error));
        }

        if (loaded.Value.AccountId != accountId)
        {
            return Result.Fail(
                CharacterErrors.NotOwnedError("The character does not belong to the authenticated account."));
        }

        using var claim = await _claims.TryClaimAsync(characterId, cancellationToken).ConfigureAwait(false);
        if (claim is null)
        {
            return Result.Fail(CharacterErrors.InUseError());
        }

        var deleted = await scope.Characters.DeleteAsync(characterId, cancellationToken).ConfigureAwait(false);
        return deleted.IsSuccess ? deleted : Result.Fail(MapPersistenceError(deleted.Error));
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

        // Capture live custody before the read: a pickup, drop, or zone release that lands while the row
        // is in flight must not be lost or duplicated by reconciling against stale observations.
        var ticket = _liveCustody?.BeginLoad(characterId) ?? default;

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

        // Reconcile the row against live custody before the spawn components and the session snapshot are
        // built, so live ground stacks stay on the ground and released stacks return to the owner once.
        if (_liveCustody is not null)
        {
            record = _liveCustody.CompleteLoad(in ticket, record);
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

    private static Error MapCreateError(Error error) =>
        error.Code == PersistenceErrors.Duplicate
            ? CharacterErrors.NameTakenError()
            : MapPersistenceError(error);

    private static Error MapPersistenceError(Error error) =>
        error.Code == PersistenceErrors.NotFound
            ? CharacterErrors.NotFoundError("The character does not exist.")
            : CharacterErrors.PersistenceFailedError(error);
}
