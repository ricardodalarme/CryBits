using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Trade;

/// <summary>Accept a trade invite.</summary>
/// <param name="Target">The player who invited.</param>
[Command("rpg.trade_accept")]
public readonly partial record struct AcceptTrade(EntityHandle Target) : ICheckedCommand
{
    /// <inheritdoc />
    public void Check()
    {
        CommandGuard.Required(Target, nameof(Target));
    }
}
