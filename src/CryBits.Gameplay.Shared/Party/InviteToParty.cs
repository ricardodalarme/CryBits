using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Party;

/// <summary>Invite to the party.</summary>
/// <param name="Target">The target.</param>
[Command("rpg.party_invite")]
public readonly partial record struct InviteToParty(EntityHandle Target) : ICheckedCommand
{
    /// <inheritdoc />
    public void Check()
    {
        CommandGuard.Required(Target, nameof(Target));
    }
}
