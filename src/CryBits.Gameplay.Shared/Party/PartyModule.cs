using CryBits.Contracts.Commands;
using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Party;

/// <summary>The shared part of this feature: the commands and events that cross the network.</summary>
public sealed class PartyModule : IGameModule
{
    /// <inheritdoc />
    public void Configure(GameBuilder game)
    {
        ArgumentNullException.ThrowIfNull(game);
        game.AddCommand<InviteToParty>()
            .AddCommand<AcceptParty>()
            .AddCommand<LeaveParty>()
            .AddEvent<PartyChangedEvent>()
            .AddEvent<PartyRosterNotice>()
            .AddRefusal(CommandRejectionReason.SameParty, "You cannot hurt your own party.");
    }
}
