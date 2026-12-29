using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Shared.Social;

/// <summary>Look at what another player leaves open.</summary>
/// <param name="Target">The player.</param>
[Command("rpg.inspect", PerSecond = 4)]
public readonly partial record struct InspectPlayer(EntityHandle Target) : ICheckedCommand
{
    /// <inheritdoc />
    public void Check() => CommandGuard.Required(Target, nameof(Target));
}
