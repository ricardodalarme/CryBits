using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Trade;

/// <summary>Confirm the offer version the client saw, or -1 for the current one.</summary>
/// <param name="Target">The target.</param>
/// <param name="Version">The version.</param>
[Command("rpg.trade_confirm")]
public readonly partial record struct ConfirmTrade(EntityHandle Target, int Version) : ICheckedCommand
{
    /// <summary>The version that confirms whatever offer version is current.</summary>
    public const int CurrentOfferVersion = -1;

    /// <inheritdoc />
    public void Check()
    {
        CommandGuard.Required(Target, nameof(Target));
        if (Version < CurrentOfferVersion)
        {
            throw new CommandValidationException(
                CommandRejectionReason.OutOfRange,
                $"{nameof(Version)} must be {CurrentOfferVersion} or a non-negative offer version."
            );
        }
    }
}
