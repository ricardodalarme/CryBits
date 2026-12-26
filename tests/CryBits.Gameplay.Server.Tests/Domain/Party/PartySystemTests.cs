using CryBits.Contracts.Modules;
using CryBits.Contracts.Common;
using CryBits.Gameplay.Shared.Party;
using CryBits.Gameplay.Server.Party;
using CryBits.Simulation.Scheduling;

namespace CryBits.Gameplay.Server.Tests.Domain.Party;

/// <summary>
/// Covers the party system's command mapping: a leave declines an outstanding invite, and an expired or
/// missing invite is reported instead of being hidden behind the leave failure.
/// </summary>
public sealed class PartySystemTests
{
    /// <summary>A leave from an invited player declines the invitation and records the fact.</summary>
    [Fact]
    public void Leave_declines_an_outstanding_invite()
    {
        var zone = new DomainZone(DomainTestKit.Content());
        var leader = zone.AddPlayer(1);
        var target = zone.AddPlayer(2);

        zone.AddCommand(new PlayerCommand<InviteToParty>(leader, 1, new InviteToParty(target)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);
        Assert.Equal(1, zone.Party.PendingInviteCount);

        zone.AddCommand(new PlayerCommand<LeaveParty>(target, 2, new LeaveParty()));
        zone.RunPhase(SystemPhase.GlobalDomain, 2);

        Assert.Empty(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(0, zone.Party.PendingInviteCount);
        Assert.Contains(
            zone.Party.PendingChanges.ToArray(),
            change => change.Kind == PartyChangeKind.Declined
                && change.Member.Equals(zone.World.Entities.Key(target)));
    }

    /// <summary>A leave with an expired invite rejects explicitly and records no decline.</summary>
    [Fact]
    public void Leave_with_an_expired_invite_is_rejected_without_a_decline()
    {
        var zone = new DomainZone(DomainTestKit.Content());
        var leader = zone.AddPlayer(1);
        var target = zone.AddPlayer(2);

        zone.AddCommand(new PlayerCommand<InviteToParty>(leader, 1, new InviteToParty(target)));
        zone.RunPhase(SystemPhase.GlobalDomain, 1);

        zone.AddCommand(new PlayerCommand<LeaveParty>(target, 2, new LeaveParty()));
        zone.RunPhase(SystemPhase.GlobalDomain, 1 + PartyRules.Default.InviteExpiryTicks);

        var rejection = Assert.Single(zone.Events<CommandRejectedEvent>().ToArray());
        Assert.Equal(CommandRejectionReason.InvalidState, rejection.Reason);
        Assert.Equal(0, zone.Party.PendingInviteCount);
        Assert.DoesNotContain(
            zone.Party.PendingChanges.ToArray(),
            change => change.Kind == PartyChangeKind.Declined);
    }
}
