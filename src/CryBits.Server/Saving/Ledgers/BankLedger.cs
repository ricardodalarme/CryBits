using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Bank;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Persistence.Outbox;
using CryBits.Persistence.Records;
using CryBits.Persistence.Repositories;
using Microsoft.Extensions.Logging;

namespace CryBits.Server.Saving.Ledgers;

/// <summary>
/// Keeps what banks hold and stores every move as one transaction with the character who made it, so neither
/// a crash nor a failed write can lose or copy anything.
/// </summary>
/// <remarks>
/// <para>
/// A bank is read into memory when a character of its owner is selected and the memory is what counts from
/// then on; it is never dropped, so a write that is still on its way cannot be overtaken by a stale read.
/// Like trades, a move is staged until its zone tick commits.
/// </para>
/// <para>Guarded by the gate of <see cref="CharacterRoster"/>.</para>
/// </remarks>
public sealed class BankLedger : IBankVaults, IZoneStagedLedger
{
    private const ulong BankChangeDomain = 0x62616E6B2E6D7600UL;

    private readonly ICharacterPersistenceWorker _worker;
    private readonly SaveScheduler _scheduler;
    private readonly CharacterRoster _roster;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly ItemHistoryWriter? _history;

    private readonly Dictionary<(string Owner, Guid Bank), BankVault> _vaults = [];
    private readonly HashSet<string> _loaded = [with(StringComparer.Ordinal)];
    private readonly HashSet<(string Owner, Guid Bank)> _unreadable = [];
    private readonly List<Staged> _staged = [];
    private readonly Dictionary<EntityKey, Guid> _unstored = [];
    private readonly Dictionary<string, HashSet<Guid>> _unstoredByOwner = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, int> _loadingPins = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, HashSet<Guid>> _pendingBind = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, long> _ownerGeneration = [with(StringComparer.Ordinal)];
    private readonly HashSet<string> _evictable = [with(StringComparer.Ordinal)];
    private readonly Dictionary<string, (EntityKey Holder, long Tick)> _holders = [with(StringComparer.Ordinal)];
    private ZoneId _stagingZone = ZoneId.Empty;
    private long _sequence;

    /// <summary>The number of bank owners (characters or accounts) currently cached in memory.</summary>
    public int LoadedOwnerCount
    {
        get
        {
            lock (_roster.Gate)
            {
                return _loaded.Count;
            }
        }
    }

    /// <summary>The number of bank vaults currently cached in memory.</summary>
    public int CachedVaultCount
    {
        get
        {
            lock (_roster.Gate)
            {
                return _vaults.Count;
            }
        }
    }

    internal BankLedger(
        ICharacterPersistenceWorker worker,
        SaveScheduler scheduler,
        CharacterRoster roster,
        TimeProvider timeProvider,
        ILogger logger,
        ItemHistoryWriter? history
    )
    {
        _worker = worker;
        _scheduler = scheduler;
        _roster = roster;
        _timeProvider = timeProvider;
        _logger = logger;
        _history = history;
    }

    /// <summary>Reads the banks a character can reach, unless memory already holds them.</summary>
    public async Task LoadAsync(
        IBankRepository banks,
        CharacterRecord character,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(banks);
        ArgumentNullException.ThrowIfNull(character);

        string[] allOwners = [BankRecord.CharacterOwner(character.Id), BankRecord.AccountOwner(character.AccountId)];
        string[] toFetch;
        Dictionary<string, long>? snapshotGen = null;

        lock (_roster.Gate)
        {
            foreach (var owner in allOwners)
            {
                _loadingPins[owner] = _loadingPins.GetValueOrDefault(owner) + 1;
                _evictable.Remove(owner);
            }

            toFetch = [.. allOwners.Where(owner => !_loaded.Contains(owner))];
            if (toFetch.Length > 0)
            {
                snapshotGen = new Dictionary<string, long>(toFetch.Length, StringComparer.Ordinal);
                foreach (var owner in toFetch)
                {
                    snapshotGen[owner] = _ownerGeneration.GetValueOrDefault(owner);
                }
            }
        }

        try
        {
            var records =
                toFetch.Length == 0 ? [] : await banks.ListAsync(toFetch, cancellationToken).ConfigureAwait(false);

            lock (_roster.Gate)
            {
                if (toFetch.Length > 0)
                {
                    var validOwners = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var owner in toFetch)
                    {
                        if (
                            _ownerGeneration.GetValueOrDefault(owner) == snapshotGen![owner]
                            && !_loaded.Contains(owner)
                        )
                        {
                            validOwners.Add(owner);
                        }
                    }

                    foreach (var record in records)
                    {
                        if (!validOwners.Contains(record.Owner))
                        {
                            continue;
                        }

                        var key = (record.Owner, record.BankId);
                        if (TryParse(record.StateJson, out var vault))
                        {
                            _ = _vaults.TryAdd(key, vault);
                        }
                        else
                        {
                            // Left as it is stored: a bank nobody can read must not be written over.
                            _unreadable.Add(key);
                            _logger.LogError(
                                "The bank {BankId} of {Owner} cannot be read; it stays closed.",
                                record.BankId,
                                record.Owner
                            );
                        }
                    }

                    _loaded.UnionWith(validOwners);
                }

                // Pin both owners until the character is bound into the roster so another character draining on
                // the same account cannot evict them in the SelectAsync -> BindCharacter window.
                if (!_roster.ByCharacter.ContainsKey(character.Id))
                {
                    foreach (var owner in allOwners)
                    {
                        if (!_pendingBind.TryGetValue(owner, out var chars))
                        {
                            chars = [];
                            _pendingBind[owner] = chars;
                        }

                        chars.Add(character.Id);
                    }
                }

                _evictable.ExceptWith(allOwners);
            }
        }
        finally
        {
            lock (_roster.Gate)
            {
                foreach (var owner in allOwners)
                {
                    if (_loadingPins.TryGetValue(owner, out var count))
                    {
                        if (count <= 1)
                        {
                            _loadingPins.Remove(owner);
                        }
                        else
                        {
                            _loadingPins[owner] = count - 1;
                        }
                    }
                }
            }
        }
    }

    // Groups kept free for trades and pickups when players use their banks.
    private const int SpareGroups = 64;

    /// <inheritdoc />
    public bool TryHold(EntityKey character, Tick tick)
    {
        lock (_roster.Gate)
        {
            if (!_roster.ByKey.TryGetValue(character, out var entry))
            {
                return false;
            }

            var account = BankRecord.AccountOwner(entry.Raw.AccountId);
            if (
                _holders.TryGetValue(account, out var held)
                && held.Holder != character
                && tick.Value - held.Tick <= 1
                && _roster.ByKey.ContainsKey(held.Holder)
            )
            {
                return false;
            }

            _holders[account] = (character, tick.Value);
            return true;
        }
    }

    /// <inheritdoc />
    public void Release(EntityKey character)
    {
        lock (_roster.Gate)
        {
            if (
                _roster.ByKey.TryGetValue(character, out var entry)
                && BankRecord.AccountOwner(entry.Raw.AccountId) is var account
                && _holders.TryGetValue(account, out var held)
                && held.Holder == character
            )
            {
                _holders.Remove(account);
            }
        }
    }

    /// <inheritdoc />
    public bool IsBusy(EntityKey character)
    {
        lock (_roster.Gate)
        {
            foreach (var staged in _staged)
            {
                if (staged.Change.Character == character)
                {
                    return true;
                }
            }

            return (_unstored.TryGetValue(character, out var changeId) && _worker.IsJointSavePending(changeId))
                || !_worker.CanEnqueueTrades(_staged.Count + SpareGroups);
        }
    }

    /// <inheritdoc />
    public bool Holds(EntityKey character, ContentId<BankDefinition> bank, BankPlace place)
    {
        lock (_roster.Gate)
        {
            if (place != BankPlace.Shared || !_roster.ByKey.TryGetValue(character, out var entry))
            {
                return false;
            }

            var vault = Current((BankRecord.AccountOwner(entry.Raw.AccountId), bank.Value));
            return vault.Money > 0 || !vault.Items.IsEmpty;
        }
    }

    /// <inheritdoc />
    public bool TryRead(EntityKey character, ContentId<BankDefinition> bank, BankPlace place, out BankVault vault)
    {
        lock (_roster.Gate)
        {
            vault = BankVault.Empty;
            if (!TryOwnerLocked(character, place, out var owner) || _unreadable.Contains((owner, bank.Value)))
            {
                return false;
            }

            vault = Current((owner, bank.Value));
            return true;
        }
    }

    /// <inheritdoc />
    public bool TryRecord(in BankChange change)
    {
        lock (_scheduler.HandoverGate)
            lock (_roster.Gate)
            {
                if (_scheduler.IsSealed || !TryOwnerLocked(change.Character, change.Place, out var owner))
                {
                    return false;
                }

                var staged = new Staged(change, (owner, change.Bank.Value));
                if (!_stagingZone.IsEmpty)
                {
                    _staged.Add(staged);
                    return true;
                }

                return CommitLocked(in staged);
            }
    }

    // Who owns a part, when this character may use it: the shared one only while holding it.
    private bool TryOwnerLocked(EntityKey character, BankPlace place, out string owner)
    {
        owner = string.Empty;
        if (
            place is not (BankPlace.Personal or BankPlace.Shared)
            || !_roster.ByKey.TryGetValue(character, out var entry)
        )
        {
            return false;
        }

        if (place == BankPlace.Shared)
        {
            owner = BankRecord.AccountOwner(entry.Raw.AccountId);
            if (!_holders.TryGetValue(owner, out var held) || held.Holder != character)
            {
                return false;
            }
        }
        else
        {
            owner = BankRecord.CharacterOwner(entry.CharacterId);
        }

        return _loaded.Contains(owner);
    }

    bool IZoneStagedLedger.HasStaged => _staged.Count > 0;

    void IZoneStagedLedger.BeginZone(ZoneId zone)
    {
        lock (_roster.Gate)
        {
            _staged.Clear();
        }

        _stagingZone = zone;
    }

    void IZoneStagedLedger.CloseZone() => _stagingZone = ZoneId.Empty;

    void IZoneStagedLedger.DiscardStaged()
    {
        lock (_roster.Gate)
        {
            _staged.Clear();
        }

        _stagingZone = ZoneId.Empty;
    }

    void IZoneStagedLedger.AddStagedKeys(HashSet<EntityKey> saved)
    {
        foreach (var staged in _staged)
        {
            saved.Add(staged.Change.Character);
        }
    }

    int IZoneStagedLedger.PrepareStaged(ZoneId zone) => _staged.Count;

    void IZoneStagedLedger.CommitStaged(ZoneId zone)
    {
        for (var index = 0; index < _staged.Count; index++)
        {
            var staged = _staged[index];
            bool committed;
            lock (_scheduler.HandoverGate)
                lock (_roster.Gate)
                {
                    committed = CommitLocked(in staged);
                }

            if (!committed)
            {
                _logger.LogError(
                    "A staged bank move in zone {ZoneId} was refused when its zone committed; the tick is aborted.",
                    zone
                );
                throw ItemLedger.CommitRefusal(
                    $"A staged bank move of zone {zone} was refused when its zone committed; the zone tick must not commit."
                );
            }
        }
    }

    // The newest state: what this tick already staged, else what was last handed to the worker.
    private BankVault Current((string Owner, Guid Bank) key)
    {
        for (var index = _staged.Count - 1; index >= 0; index--)
        {
            if (_staged[index].Key == key)
            {
                return _staged[index].Change.Vault;
            }
        }

        return _vaults.GetValueOrDefault(key) ?? BankVault.Empty;
    }

    private bool CommitLocked(in Staged staged)
    {
        var change = staged.Change;
        if (_scheduler.IsSealed || !_roster.ByKey.TryGetValue(change.Character, out var entry))
        {
            return false;
        }

        var record = _roster.BuildInventoryRecordLocked(
            entry,
            entry.Raw,
            change.Inventory,
            change.Equipment,
            change.Tick.Value
        );
        var now = _timeProvider.GetUtcNow();
        // The clock keeps the identity new after a restart, when ticks and this count start over: a change that
        // repeats an identity counts as already stored, and its history would be dropped.
        var changeId = JointSaves.ChangeId(BankChangeDomain, record.Id, unchecked(now.UtcTicks + _sequence++));
        var json = string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"tick":{{change.Tick.Value}},"character":"{{record.Id}}","bank":"{{change.Bank.Value}}"}"""
        );
        var message = new OutboxMessage(changeId, "bank.moved", json, now, ProcessedAt: null, Attempts: 0)
        {
            History = _history?.BuildBankRows(change) ?? [],
            Banks = [new BankRecord(staged.Key.Owner, staged.Key.Bank, Write(change.Vault), now)],
        };

        if (!_worker.TryEnqueueChange(record, message))
        {
            return false;
        }

        _scheduler.Queue.Discard(record.Id);
        CharacterRoster.UpdateEntryRawLocked(entry, record, change.Tick.Value);
        CharacterRoster.MarkPlayedLocked(entry, record.State.PlayedTicks, change.Tick.Value);
        _vaults[staged.Key] = change.Vault;
        _unstored[change.Character] = changeId;
        if (!_unstoredByOwner.TryGetValue(staged.Key.Owner, out var pendingIds))
        {
            pendingIds = [];
            _unstoredByOwner[staged.Key.Owner] = pendingIds;
        }

        pendingIds.Add(changeId);
        _ownerGeneration[staged.Key.Owner] = _ownerGeneration.GetValueOrDefault(staged.Key.Owner) + 1;
        _evictable.Remove(staged.Key.Owner);
        return true;
    }

    /// <summary>Releases any pre-bind pin held for a character once it is bound in <see cref="CharacterRoster"/>.</summary>
    internal void ReleasePendingBindLocked(Guid characterId, Guid accountId)
    {
        ReleasePendingBindOwnerLocked(BankRecord.CharacterOwner(characterId), characterId);
        ReleasePendingBindOwnerLocked(BankRecord.AccountOwner(accountId), characterId);
    }

    private void ReleasePendingBindOwnerLocked(string owner, Guid characterId)
    {
        if (_pendingBind.TryGetValue(owner, out var chars) && chars.Remove(characterId) && chars.Count == 0)
        {
            _pendingBind.Remove(owner);
        }
    }

    /// <summary>Marks a departing character's personal and account bank owners as eligible for eviction.</summary>
    internal void MarkEvictableLocked(Guid characterId, Guid accountId)
    {
        ReleasePendingBindLocked(characterId, accountId);
        _evictable.Add(BankRecord.CharacterOwner(characterId));
        _evictable.Add(BankRecord.AccountOwner(accountId));
        EvictMarkedLocked();
    }

    /// <summary>Evicts any previously marked bank owners whose pending saves have finished.</summary>
    internal void EvictPending()
    {
        lock (_roster.Gate)
        {
            if (_evictable.Count == 0)
            {
                return;
            }

            EvictMarkedLocked();
        }
    }

    private void EvictMarkedLocked()
    {
        if (_evictable.Count == 0)
        {
            return;
        }

        // Prune completed unstored tracking entries so disconnected characters do not linger in _unstored.
        if (_unstored.Count > 0)
        {
            List<EntityKey>? completedCharacters = null;
            foreach (var (key, changeId) in _unstored)
            {
                if (!_worker.IsJointSavePending(changeId))
                {
                    completedCharacters ??= [];
                    completedCharacters.Add(key);
                }
            }

            if (completedCharacters is not null)
            {
                foreach (var key in completedCharacters)
                {
                    _unstored.Remove(key);
                }
            }
        }

        if (_holders.Count > 0)
        {
            List<string>? staleHolders = null;
            foreach (var (account, held) in _holders)
            {
                if (!_roster.ByKey.ContainsKey(held.Holder))
                {
                    staleHolders ??= [];
                    staleHolders.Add(account);
                }
            }

            if (staleHolders is not null)
            {
                foreach (var account in staleHolders)
                {
                    _holders.Remove(account);
                }
            }
        }

        List<string>? evicted = null;
        List<string>? reactivated = null;
        foreach (var owner in _evictable)
        {
            if (IsOwnerInRosterLocked(owner))
            {
                reactivated ??= [];
                reactivated.Add(owner);
                continue;
            }

            if (
                _loadingPins.GetValueOrDefault(owner) > 0
                || (_pendingBind.TryGetValue(owner, out var pendingChars) && pendingChars.Count > 0)
            )
            {
                continue;
            }

            if (HasStagedForOwnerLocked(owner))
            {
                continue;
            }

            if (_unstoredByOwner.TryGetValue(owner, out var pendingIds))
            {
                pendingIds.RemoveWhere(id => !_worker.IsJointSavePending(id));
                if (pendingIds.Count > 0)
                {
                    continue;
                }

                _unstoredByOwner.Remove(owner);
            }

            evicted ??= [];
            evicted.Add(owner);
        }

        if (reactivated is not null)
        {
            foreach (var owner in reactivated)
            {
                _evictable.Remove(owner);
            }
        }

        if (evicted is null)
        {
            return;
        }

        var evictedSet = new HashSet<string>(evicted, StringComparer.Ordinal);
        foreach (var owner in evicted)
        {
            _evictable.Remove(owner);
            _loaded.Remove(owner);
            _holders.Remove(owner);
            _ownerGeneration.Remove(owner);
        }

        List<(string Owner, Guid Bank)>? vaultKeys = null;
        foreach (var key in _vaults.Keys)
        {
            if (evictedSet.Contains(key.Owner))
            {
                vaultKeys ??= [];
                vaultKeys.Add(key);
            }
        }

        if (vaultKeys is not null)
        {
            foreach (var key in vaultKeys)
            {
                _vaults.Remove(key);
            }
        }

        _unreadable.RemoveWhere(key => evictedSet.Contains(key.Owner));
    }

    private bool IsOwnerInRosterLocked(string owner)
    {
        foreach (var entry in _roster.ByCharacter.Values)
        {
            if (
                string.Equals(BankRecord.CharacterOwner(entry.CharacterId), owner, StringComparison.Ordinal)
                || string.Equals(BankRecord.AccountOwner(entry.Raw.AccountId), owner, StringComparison.Ordinal)
            )
            {
                return true;
            }
        }

        return false;
    }

    private bool HasStagedForOwnerLocked(string owner)
    {
        for (var index = 0; index < _staged.Count; index++)
        {
            if (string.Equals(_staged[index].Key.Owner, owner, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    internal static string Write(BankVault vault) =>
        JsonSerializer.Serialize(
            new Stored(
                vault.Money,
                [
                    .. vault.Items.Select(static pair => new StoredStack(
                        pair.Key,
                        pair.Value.Item.Value,
                        pair.Value.Amount
                    )),
                ],
                vault.BoughtTabs
            )
        );

    internal static bool TryParse(string json, out BankVault vault)
    {
        vault = BankVault.Empty;
        try
        {
            var stored = JsonSerializer.Deserialize<Stored>(json);
            if (stored is null || stored.Money < 0 || stored.BoughtTabs < 0 || stored.Items.IsDefault)
            {
                return false;
            }

            var items = ImmutableSortedDictionary.CreateBuilder<int, ItemStack>();
            foreach (var stack in stored.Items)
            {
                if (stack.Slot < 0 || stack.Amount <= 0 || stack.Item == Guid.Empty || items.ContainsKey(stack.Slot))
                {
                    return false;
                }

                items.Add(stack.Slot, new ItemStack(new ContentId<ItemDefinition>(stack.Item), stack.Amount));
            }

            vault = new BankVault(stored.Money, items.ToImmutable(), stored.BoughtTabs);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private sealed record Stored(int Money, ImmutableArray<StoredStack> Items, int BoughtTabs = 0);

    private sealed record StoredStack(int Slot, Guid Item, int Amount);

    private readonly record struct Staged(BankChange Change, (string Owner, Guid Bank) Key);
}
