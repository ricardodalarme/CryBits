using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Trade;

/// <summary>Invite to a trade.</summary>
/// <param name="Target">The target.</param>
[Command("rpg.trade_invite")]
public readonly partial record struct InviteToTrade(EntityHandle Target);
