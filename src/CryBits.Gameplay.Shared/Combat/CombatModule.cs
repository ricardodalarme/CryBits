using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Combat;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class CombatModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<AttackState>()
            .AddCommand<Attack>()
            .AddEvent<DamageDealtEvent>()
            .AddEvent<SwungEvent>()
            .AddRefusal(CommandRejectionReason.SafeArea, "Players cannot fight here.")
            .AddRefusal(CommandRejectionReason.TargetProtected, "That player is protected right now.")
            .AddRefusal(CommandRejectionReason.InCombat, "Not while you are in combat.")
            .AddRefusal(CommandRejectionReason.Moved, "You moved, so you stopped.")
            .AddRefusal(CommandRejectionReason.Attacked, "You were hit, so you stopped.");
    }
}
