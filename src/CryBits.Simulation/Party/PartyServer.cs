using System.Runtime.InteropServices;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Party;
using CryBits.Simulation.Modules;

namespace CryBits.Simulation.Party;

/// <summary>The server part of this feature's wire: what it receives and who is told what happened.</summary>
public sealed class PartyServer : IServerModule
{
    /// <inheritdoc />
    public void Configure(ServerBuilder server)
    {
        ArgumentNullException.ThrowIfNull(server);
        server
            .ReceiveCommand<InviteToParty, PartyInviteCommand>(static c =>
                new PartyInviteCommand(c.Actor, c.Sequence, c.Command.Target))
            .ReceiveCommand<AcceptParty, PartyAcceptCommand>(static c =>
                new PartyAcceptCommand(c.Actor, c.Sequence, c.Command.Leader))
            .ReceiveCommand<LeaveParty, PartyLeaveCommand>(static c =>
                new PartyLeaveCommand(c.Actor, c.Sequence))
            .SendEvent<PartyChangedEvent>(static (in PartyChangedEvent f, IEventViewer viewer) => true)
            .SendEvent<PartyRosterEvent, PartyRosterNotice>(ShowRoster);
    }

    // A roster goes to the players on it only.
    private static bool ShowRoster(in PartyRosterEvent fact, IEventViewer viewer, out PartyRosterNotice notice)
    {
        var count = Math.Clamp(fact.MemberCount, 0, PartyRosterEvent.MaxMembers);
        var members = fact.Members;
        var lines = new PartyMemberLine[count];
        var member = false;
        for (var index = 0; index < count; index++)
        {
            var state = members[index];
            member |= viewer.Is(state.Member);
            lines[index] = new PartyMemberLine(state.Member, state.Name.ToString(), state.Hp, state.MaxHp);
        }

        notice = new PartyRosterNotice(
            fact.Party, fact.Leader, ImmutableCollectionsMarshal.AsImmutableArray(lines), fact.Tick);
        return member;
    }
}
