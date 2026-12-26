using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Trade;

/// <summary>Confirm the offer version the client saw, or -1 for the current one.</summary>
/// <param name="Target">The target.</param>
/// <param name="Version">The version.</param>
[Command("rpg.trade_confirm")]
public readonly partial record struct ConfirmTrade(EntityHandle Target, int Version);
