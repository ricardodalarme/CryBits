using CryBits.Content.Definitions;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Gameplay.Shared.Bank;

/// <summary>The bank a player has open, and where they stood when they opened it.</summary>
/// <param name="Bank">The open bank, or empty when none is.</param>
/// <param name="Map">The map they stood on.</param>
/// <param name="At">Where they stood; walking away from it closes the bank.</param>
/// <param name="Shown">Whether the contents were sent to the player.</param>
/// <param name="Viewing">The part looked at; the shared part is held while it is.</param>
[Component("rpg.bank_session", SeenBy = Audience.Owner, EveryPlayer = true)]
public readonly record struct BankSession(
    ContentId<BankDefinition> Bank,
    MapId Map,
    WorldPosition At,
    bool Shown,
    BankPlace Viewing = BankPlace.Personal
) : IPlaceBound<BankSession>
{
    /// <inheritdoc />
    public static BankSession AtNewPlace(BankSession value) => default;

    /// <summary>Whether a bank is open.</summary>
    public bool IsOpen => !Bank.IsEmpty;
}
