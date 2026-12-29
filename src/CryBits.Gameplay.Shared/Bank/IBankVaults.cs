using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Inventory;

namespace CryBits.Gameplay.Shared.Bank;

/// <summary>One change between a bag and a bank, which must be stored as one thing.</summary>
/// <param name="Character">The character who made it.</param>
/// <param name="Tick">The tick.</param>
/// <param name="Before">The bag before the change.</param>
/// <param name="Inventory">The bag after the change.</param>
/// <param name="Equipment">The worn equipment, when the character has any.</param>
/// <param name="Bank">The bank.</param>
/// <param name="Place">The part of the bank that changed.</param>
/// <param name="Vault">That part after the change.</param>
public readonly record struct BankChange(
    EntityKey Character,
    Tick Tick,
    InventoryState Before,
    InventoryState Inventory,
    EquipmentState? Equipment,
    ContentId<BankDefinition> Bank,
    BankPlace Place,
    BankVault Vault
)
{
    /// <summary>The game's money item, or empty when it has none.</summary>
    public ContentId<ItemDefinition> Currency { get; init; }

    /// <summary>The money of the change that was paid away, not put into the bank: a fee or a tab's price.</summary>
    public int Spent { get; init; }
}

/// <summary>
/// Keeps what banks hold. Who owns a part (a character, an account, later a guild) is this port's business:
/// the simulation only names the character at the counter and the part.
/// </summary>
/// <remarks>Tick-thread-only and non-blocking.</remarks>
public interface IBankVaults
{
    /// <summary>
    /// Takes the shared part for one character, or keeps it. No other character of the account can use it
    /// until the holder releases it, leaves, or stops calling this every tick.
    /// </summary>
    /// <returns><see langword="false"/> when another character of the account holds it.</returns>
    bool TryHold(EntityKey character, Tick tick);

    /// <summary>Gives the shared part up.</summary>
    void Release(EntityKey character);

    /// <summary>Whether a change of this character is still on its way to storage.</summary>
    bool IsBusy(EntityKey character);

    /// <summary>Whether the part has anything in it, whoever holds it.</summary>
    bool Holds(EntityKey character, ContentId<BankDefinition> bank, BankPlace place);

    /// <summary>Reads one part, with the changes of this tick.</summary>
    /// <returns><see langword="false"/> when this character may not use it now.</returns>
    bool TryRead(EntityKey character, ContentId<BankDefinition> bank, BankPlace place, out BankVault vault);

    /// <summary>Records a change. The bag and the bank part change together or not at all.</summary>
    /// <returns><see langword="false"/> when it cannot be stored, so nothing may change.</returns>
    bool TryRecord(in BankChange change);
}

/// <summary>Banks kept in memory, for a zone without storage such as a test world.</summary>
/// <param name="accountOf">Whose account a character is on; each has their own when <see langword="null"/>.</param>
public sealed class MemoryBankVaults(Func<EntityKey, EntityKey>? accountOf = null) : IBankVaults
{
    private readonly Dictionary<(EntityKey, ContentId<BankDefinition>, BankPlace), BankVault> _vaults = [];
    private readonly Dictionary<EntityKey, (EntityKey Holder, Tick Tick)> _holders = [];

    /// <inheritdoc />
    public bool TryHold(EntityKey character, Tick tick)
    {
        var account = AccountOf(character);
        if (
            _holders.TryGetValue(account, out var held)
            && held.Holder != character
            && tick.Value - held.Tick.Value <= 1
        )
        {
            return false;
        }

        _holders[account] = (character, tick);
        return true;
    }

    /// <inheritdoc />
    public void Release(EntityKey character)
    {
        var account = AccountOf(character);
        if (_holders.TryGetValue(account, out var held) && held.Holder == character)
        {
            _holders.Remove(account);
        }
    }

    /// <inheritdoc />
    public bool IsBusy(EntityKey character) => false;

    /// <inheritdoc />
    public bool Holds(EntityKey character, ContentId<BankDefinition> bank, BankPlace place) =>
        _vaults.TryGetValue((Owner(character, place), bank, place), out var vault)
        && (vault.Money > 0 || !vault.Items.IsEmpty);

    /// <inheritdoc />
    public bool TryRead(EntityKey character, ContentId<BankDefinition> bank, BankPlace place, out BankVault vault)
    {
        vault = _vaults.GetValueOrDefault((Owner(character, place), bank, place)) ?? BankVault.Empty;
        return true;
    }

    /// <inheritdoc />
    public bool TryRecord(in BankChange change)
    {
        _vaults[(Owner(change.Character, change.Place), change.Bank, change.Place)] = change.Vault;
        return true;
    }

    private EntityKey AccountOf(EntityKey character) => accountOf?.Invoke(character) ?? character;

    private EntityKey Owner(EntityKey character, BankPlace place) =>
        place == BankPlace.Shared ? AccountOf(character) : character;
}
