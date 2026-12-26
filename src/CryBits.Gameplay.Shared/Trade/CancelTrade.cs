using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Trade;

/// <summary>Cancel a trade.</summary>
/// <param name="Target">The target.</param>
[Command("rpg.trade_cancel")]
public readonly partial record struct CancelTrade(EntityHandle Target);
