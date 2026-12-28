using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Results;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Characters;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Persistence.Models;
using CryBits.Server.Accounts.Login;
using CryBits.Server.Admin;
using CryBits.Server.Saving;
using CryBits.Server.Saving.Ledgers;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CryBits.Server.Accounts.Characters;

/// <summary>
/// The default character lifecycle over durable repositories.
/// </summary>
/// <remarks>
/// Every database call opens its own scope and runs on the calling thread's async continuation. The
/// tick thread never calls this service; a session actor invokes it at an off-tick boundary.
/// </remarks>
public sealed class CharacterService : ICharacterService, IDisposable
{
    /// <summary>How many characters one account may own; the protocol lists this many.</summary>
    public const int MaxPerAccount = 8;

    private readonly IPersistenceStoreFactory _storeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly CharacterClaims _claims;
    private readonly ModerationCache? _moderation;
    private readonly DeletedCharacters? _deleted;
    private readonly BankLedger? _banks;
    private readonly ILogger<CharacterService> _logger;

    // One server owns the database, so counting and inserting under one lock keeps the cap.
    private readonly SemaphoreSlim _createGate = new(1, 1);

    /// <summary>Creates the service.</summary>
    /// <param name="storeFactory">The persistence scope factory.</param>
    /// <param name="timeProvider">The clock, or <see langword="null"/> for the system clock.</param>
    /// <param name="claims">The registry of characters in use, shared with the sessions.</param>
    /// <param name="moderation">The mute view told who owns each selected character, or <see langword="null"/>.</param>
    /// <param name="deletedCharacters">Where deletions are reported to the world, or <see langword="null"/>.</param>
    /// <param name="banks">Loads a character's banks when it is selected.</param>
    /// <param name="logger">The logger that reports a failed staff-role read, or <see langword="null"/> for a null logger.</param>
    /// <exception cref="ArgumentNullException">A required dependency is <see langword="null"/>.</exception>
    public CharacterService(
        IPersistenceStoreFactory storeFactory,
        TimeProvider? timeProvider = null,
        CharacterClaims? claims = null,
        ModerationCache? moderation = null,
        DeletedCharacters? deletedCharacters = null,
        BankLedger? banks = null,
        ILogger<CharacterService>? logger = null
    )
    {
        _deleted = deletedCharacters;
        _banks = banks;
        _logger = logger ?? NullLogger<CharacterService>.Instance;
        _storeFactory = storeFactory ?? throw new ArgumentNullException(nameof(storeFactory));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _claims = claims ?? new CharacterClaims();
        _moderation = moderation;
    }

    /// <inheritdoc />
    public void Dispose() => _createGate.Dispose();

    /// <inheritdoc />
    public async Task<Result<ImmutableArray<CharacterListEntry>>> ListAsync(
        Guid accountId,
        CancellationToken cancellationToken = default
    )
    {
        if (accountId == Guid.Empty)
        {
            return Result<ImmutableArray<CharacterListEntry>>.Fail(
                CharacterErrors.NotFoundError("An account identity must not be empty.")
            );
        }

        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var records = await scope.Characters.ListByAccountAsync(accountId, cancellationToken).ConfigureAwait(false);
        if (records.IsFailure)
        {
            return Result<ImmutableArray<CharacterListEntry>>.Fail(
                CharacterErrors.PersistenceFailedError(records.Error)
            );
        }

        var entries = ImmutableArray.CreateBuilder<CharacterListEntry>(records.Value.Length);
        foreach (var record in records.Value)
        {
            entries.Add(
                new CharacterListEntry(
                    record.Id,
                    record.NameDisplay,
                    record.ClassId,
                    record.State.Level,
                    SavedLook(record.State),
                    record.State.Equipment,
                    record.State.CustomEquipment
                )
            );
        }

        return Result<ImmutableArray<CharacterListEntry>>.Ok(entries.MoveToImmutable());
    }

    /// <inheritdoc />
    public async Task<Result<CharacterRecord>> CreateAsync(
        Guid accountId,
        CreateCharacterRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        if (accountId == Guid.Empty)
        {
            return Result<CharacterRecord>.Fail(
                CharacterErrors.NotFoundError("An account identity must not be empty.")
            );
        }

        var name = request.DisplayName?.Trim() ?? string.Empty;
        if (!NameRules.IsValidCharacterName(name))
        {
            return Result<CharacterRecord>.Fail(
                CharacterErrors.InvalidNameError(
                    $"A character name must be {NameRules.MinNameLength} to {NameRules.MaxCharacterNameLength} letters, digits or spaces."
                )
            );
        }

        if (request.ClassId.IsEmpty || request.Zone.IsEmpty || request.Map.IsEmpty || request.ContentRevision.IsEmpty)
        {
            return Result<CharacterRecord>.Fail(
                CharacterErrors.MissingStateError("class, zone, map, or content revision")
            );
        }

        if (request.Level < 1 || request.MaxHp <= 0 || request.MaxMp < 0)
        {
            return Result<CharacterRecord>.Fail(CharacterErrors.MissingStateError("level or vitals"));
        }

        var now = _timeProvider.GetUtcNow();
        var state = new CharacterState(
            request.Zone,
            request.Map,
            request.World,
            request.Facing,
            request.ClassId,
            name,
            request.Level,
            request.Inventory.IsDefault ? [] : request.Inventory,
            [],
            0,
            now,
            NewCharacterSections.Create(
                request.Level,
                new VitalPools(request.MaxHp, request.MaxMp, request.MaxHp, request.MaxMp),
                new ContentId<LookDefinition>(request.LookId)
            )
        );

        var record = new CharacterRecord(
            Guid.CreateVersion7(),
            accountId,
            NameRules.Normalize(name),
            name,
            request.ClassId,
            state,
            request.ContentRevision,
            0,
            now,
            now,
            null
        );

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
        CancellationToken cancellationToken = default
    )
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
                CharacterErrors.NotOwnedError("The character does not belong to the authenticated account.")
            );
        }

        using var claim = await _claims.TryClaimAsync(characterId, cancellationToken).ConfigureAwait(false);
        if (claim is null || _claims.IsLingering(characterId))
        {
            return Result.Fail(CharacterErrors.InUseError());
        }

        var deleted = await scope.Characters.DeleteAsync(characterId, cancellationToken).ConfigureAwait(false);
        if (deleted.IsFailure)
        {
            return Result.Fail(MapPersistenceError(deleted.Error));
        }

        _deleted?.Add(characterId);
        return deleted;
    }

    /// <inheritdoc />
    public async Task<Result<CharacterSpawnRequest>> SelectAsync(
        Guid accountId,
        Guid characterId,
        byte accessLevel,
        CancellationToken cancellationToken = default
    )
    {
        if (accountId == Guid.Empty || characterId == Guid.Empty)
        {
            return Result<CharacterSpawnRequest>.Fail(
                CharacterErrors.NotFoundError("An account and character identity are required.")
            );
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
                CharacterErrors.NotOwnedError("The character does not belong to the authenticated account.")
            );
        }

        var staffRole = await scope.StaffRoles.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
        Guid staffRoleId;
        if (staffRole.IsSuccess)
        {
            staffRoleId = staffRole.Value.RoleId;
        }
        else if (staffRole.Error.Code == PersistenceErrors.NotFound)
        {
            staffRoleId = Guid.Empty;
        }
        else
        {
            _logger.LogError(
                "Reading the staff role of account {AccountId} failed with {ErrorCode}; the character cannot be selected.",
                accountId,
                staffRole.Error.Code
            );
            return Result<CharacterSpawnRequest>.Fail(MapPersistenceError(staffRole.Error));
        }

        if (_moderation is not null)
        {
            var account = await scope.Accounts.GetAsync(accountId, cancellationToken).ConfigureAwait(false);
            var now = _timeProvider.GetUtcNow();
            var mutedUntil = account.IsSuccess ? account.Value.MuteExpiresAt : null;
            var activeMute =
                account.IsSuccess
                && (account.Value.Status & AccountStatusPolicy.Muted) != 0
                && (mutedUntil is null || mutedUntil > now);
            _moderation.Track(characterId, accountId, activeMute, mutedUntil);
        }

        if (_banks is not null)
        {
            // Read now, off the tick: the simulation never waits for storage when a bank opens.
            await _banks.LoadAsync(scope.Banks, record, cancellationToken).ConfigureAwait(false);
        }

        // A character's durable identity is also its stable world entity key: a reconnect and every party
        // member use the same key, so the world-scoped party aggregate and the character binding agree
        // across sessions instead of minting a fresh key per login.
        return Result<CharacterSpawnRequest>.Ok(
            new CharacterSpawnRequest(record, new EntityKey(record.Id), accessLevel, staffRoleId)
        );
    }

    /// <inheritdoc />
    public async Task<Result<CharacterRecord>> SaveAsync(
        SessionCharacter snapshot,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var now = _timeProvider.GetUtcNow();
        var updated = snapshot.Record.WithState(snapshot.State, snapshot.Record.ContentRevision, now, now);

        await using var scope = await _storeFactory.OpenScopeAsync(cancellationToken).ConfigureAwait(false);
        var stored = await scope
            .Characters.UpdateAsync(updated, snapshot.Version, cancellationToken)
            .ConfigureAwait(false);
        return stored.IsSuccess
            ? Result<CharacterRecord>.Ok(stored.Value)
            : Result<CharacterRecord>.Fail(MapPersistenceError(stored.Error));
    }

    // A section that cannot be read shows the class sprite here; entering the world reports it.
    private static Guid SavedLook(CharacterState state)
    {
        var name = typeof(Appearance).GetCustomAttribute<ComponentAttribute>()!.Name;
        foreach (var section in state.Sections)
        {
            if (section.Name == name)
            {
                try
                {
                    var scope = new SaveScope(ContentSnapshot.Empty, Tick.Zero);
                    return Appearance.Load(section.Data, default, in scope).Look.Value;
                }
                catch (Exception exception)
                    when (exception is JsonException or FormatException or InvalidOperationException)
                {
                    return Guid.Empty;
                }
            }
        }

        return Guid.Empty;
    }

    private static Error MapCreateError(Error error) =>
        error.Code == PersistenceErrors.Duplicate ? CharacterErrors.NameTakenError() : MapPersistenceError(error);

    private static Error MapPersistenceError(Error error) =>
        error.Code == PersistenceErrors.NotFound
            ? CharacterErrors.NotFoundError("The character does not exist.")
            : CharacterErrors.PersistenceFailedError(error);
}
