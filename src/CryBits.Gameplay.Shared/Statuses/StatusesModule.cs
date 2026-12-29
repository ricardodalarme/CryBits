using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Statuses;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class StatusesModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddComponent<ActiveStatuses>()
            .AddComponent<StatusImmunity>()
            .AddCommand<CancelStatus>()
            .AddRefusal(CommandRejectionReason.StatusPrevented, "A status effect prevents that right now.");
    }
}
