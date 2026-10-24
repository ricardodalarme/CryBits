using CryBits.Core.Ids;
using CryBits.Simulation.Contracts.Events;
using CryBits.Simulation.Domain.Party;

namespace CryBits.Simulation.Tests.Domain.Party;

/// <summary>
/// Covers the party aggregate: invite, accept, leave, kick, disband, leader change, size limit,
/// deterministic expiry, duplicate membership, leader-offline dissolution, and experience sharing.
/// </summary>
public sealed class PartyRegistryTests
{
    /// <summary>An accepted invite creates the party once and records both membership facts.</summary>
    [Fact]
    public void Invite_and_accept_create_the_party()
    {
        var (registry, store) = DomainTestKit.NewPartyRegistry();
        var leader = DomainTestKit.Key(1);
        var member = DomainTestKit.Key(2);

        Assert.True(registry.TryInvite(DomainTestKit.At(0), leader, member, out var inviteFailure));
        Assert.Equal(PartyFailure.None, inviteFailure);
        Assert.Equal(1, registry.PendingInviteCount);
        Assert.Equal(0, registry.ActivePartyCount);

        Assert.True(registry.TryAccept(DomainTestKit.At(1), leader, member, out var acceptFailure));
        Assert.Equal(PartyFailure.None, acceptFailure);
        Assert.Equal(1, registry.ActivePartyCount);
        Assert.Equal(0, registry.PendingInviteCount);

        Assert.True(registry.TryGetParty(member, out var party));
        Assert.True(party.Exists);
        Assert.Equal(leader, party.Leader);
        Assert.Equal(2, party.MemberCount);
        Assert.Equal(leader, party.MemberAt(0));
        Assert.Equal(member, party.MemberAt(1));
        Assert.True(party.Contains(member));

        Assert.Contains(registry.PendingChanges.ToArray(), change =>
            change.Member.Equals(member) && change.Kind == PartyChangeKind.Invited);
        Assert.Contains(registry.PendingChanges.ToArray(), change =>
            change.Member.Equals(member) && change.Kind == PartyChangeKind.Joined);

        Assert.Equal(2, store.Writes.Count);
        Assert.All(store.Writes, write => Assert.True(write.IsMember));
    }

    /// <summary>A member of an existing party cannot be invited into a second one.</summary>
    [Fact]
    public void Duplicate_membership_is_rejected()
    {
        var (registry, _) = DomainTestKit.NewPartyRegistry();
        var leader = DomainTestKit.Key(1);
        var member = DomainTestKit.Key(2);
        var other = DomainTestKit.Key(3);

        registry.TryInvite(DomainTestKit.At(0), leader, member, out _);
        registry.TryAccept(DomainTestKit.At(1), leader, member, out _);

        Assert.False(registry.TryInvite(DomainTestKit.At(2), leader, member, out var sameLeaderFailure));
        Assert.Equal(PartyFailure.TargetInParty, sameLeaderFailure);

        Assert.False(registry.TryInvite(DomainTestKit.At(2), other, member, out var otherLeaderFailure));
        Assert.Equal(PartyFailure.TargetInParty, otherLeaderFailure);

        Assert.False(registry.TryAccept(DomainTestKit.At(3), leader, member, out var acceptFailure));
        Assert.Equal(PartyFailure.NoInvite, acceptFailure);

        Assert.True(registry.TryGetParty(member, out var party));
        Assert.Equal(2, party.MemberCount);
    }

    /// <summary>The configured size limit rejects an invite that would overflow the roster.</summary>
    [Fact]
    public void Size_limit_rejects_the_invite_that_would_overflow()
    {
        var (registry, _) = DomainTestKit.NewPartyRegistry(new PartyRules(2, 30, 60));
        var leader = DomainTestKit.Key(1);
        var member = DomainTestKit.Key(2);
        var third = DomainTestKit.Key(3);

        registry.TryInvite(DomainTestKit.At(0), leader, member, out _);
        registry.TryAccept(DomainTestKit.At(1), leader, member, out _);

        Assert.False(registry.TryInvite(DomainTestKit.At(2), leader, third, out var failure));
        Assert.Equal(PartyFailure.PartyFull, failure);
        Assert.Equal(0, registry.PendingInviteCount);
    }

    /// <summary>Only the leader may invite into an existing party.</summary>
    [Fact]
    public void A_non_leader_cannot_invite()
    {
        var (registry, _) = DomainTestKit.NewPartyRegistry();
        var leader = DomainTestKit.Key(1);
        var member = DomainTestKit.Key(2);
        var target = DomainTestKit.Key(3);

        registry.TryInvite(DomainTestKit.At(0), leader, member, out _);
        registry.TryAccept(DomainTestKit.At(1), leader, member, out _);

        Assert.False(registry.TryInvite(DomainTestKit.At(2), member, target, out var failure));
        Assert.Equal(PartyFailure.NotLeader, failure);
    }

    /// <summary>Leaving transfers leadership to the next member in join order.</summary>
    [Fact]
    public void Leaving_leader_transfers_leadership()
    {
        var (registry, _) = DomainTestKit.NewPartyRegistry(new PartyRules(4, 30, 60));
        var first = DomainTestKit.Key(1);
        var second = DomainTestKit.Key(2);
        var third = DomainTestKit.Key(3);
        JoinAll(registry, first, second, third);

        Assert.True(registry.TryLeave(DomainTestKit.At(2), first, out var failure));
        Assert.Equal(PartyFailure.None, failure);

        Assert.True(registry.TryGetParty(second, out var party));
        Assert.Equal(2, party.MemberCount);
        Assert.Equal(second, party.Leader);
        Assert.False(party.Contains(first));

        Assert.Contains(registry.PendingChanges.ToArray(), change =>
            change.Member.Equals(second) && change.Kind == PartyChangeKind.LeaderChanged);
    }

    /// <summary>A party that would be left with one member is dissolved instead.</summary>
    [Fact]
    public void Leaving_dissolves_a_party_of_two()
    {
        var (registry, store) = DomainTestKit.NewPartyRegistry();
        var leader = DomainTestKit.Key(1);
        var member = DomainTestKit.Key(2);

        registry.TryInvite(DomainTestKit.At(0), leader, member, out _);
        registry.TryAccept(DomainTestKit.At(1), leader, member, out _);

        Assert.True(registry.TryLeave(DomainTestKit.At(2), leader, out _));
        Assert.Equal(0, registry.ActivePartyCount);
        Assert.False(registry.TryGetParty(member, out _));

        Assert.Contains(registry.PendingChanges.ToArray(), change =>
            change.Member.Equals(member) && change.Kind == PartyChangeKind.Disbanded);
        Assert.Contains(store.Writes, write => write.Member.Equals(member) && !write.IsMember);
    }

    /// <summary>A kick removes one member and keeps the party for the rest.</summary>
    [Fact]
    public void Kick_removes_the_member()
    {
        var (registry, _) = DomainTestKit.NewPartyRegistry();
        var leader = DomainTestKit.Key(1);
        var second = DomainTestKit.Key(2);
        var third = DomainTestKit.Key(3);
        JoinAll(registry, leader, second, third);

        Assert.True(registry.TryKick(DomainTestKit.At(2), leader, second, out var failure));
        Assert.Equal(PartyFailure.None, failure);

        Assert.True(registry.TryGetParty(third, out var party));
        Assert.Equal(leader, party.Leader);
        Assert.Equal(2, party.MemberCount);
        Assert.False(party.Contains(second));
        Assert.Contains(registry.PendingChanges.ToArray(), change =>
            change.Member.Equals(second) && change.Kind == PartyChangeKind.Kicked);
    }

    /// <summary>A non-leader cannot kick, and a leader cannot kick outside the roster.</summary>
    [Fact]
    public void Kick_is_leader_only()
    {
        var (registry, _) = DomainTestKit.NewPartyRegistry();
        var leader = DomainTestKit.Key(1);
        var second = DomainTestKit.Key(2);
        var third = DomainTestKit.Key(3);
        var outsider = DomainTestKit.Key(4);
        JoinAll(registry, leader, second, third);

        Assert.False(registry.TryKick(DomainTestKit.At(2), second, third, out var notLeader));
        Assert.Equal(PartyFailure.NotLeader, notLeader);

        Assert.False(registry.TryKick(DomainTestKit.At(2), leader, outsider, out var unknown));
        Assert.Equal(PartyFailure.UnknownMember, unknown);
    }

    /// <summary>Disbanding removes every membership and records one fact per member.</summary>
    [Fact]
    public void Disband_removes_every_member()
    {
        var (registry, store) = DomainTestKit.NewPartyRegistry();
        var leader = DomainTestKit.Key(1);
        var second = DomainTestKit.Key(2);
        var third = DomainTestKit.Key(3);
        JoinAll(registry, leader, second, third);

        Assert.True(registry.TryDisband(DomainTestKit.At(2), leader, out var failure));
        Assert.Equal(PartyFailure.None, failure);
        Assert.Equal(0, registry.ActivePartyCount);

        var disbanded = registry.PendingChanges.ToArray()
            .Where(change => change.Kind == PartyChangeKind.Disbanded)
            .Select(change => change.Member)
            .ToArray();

        Assert.Equal(3, disbanded.Length);
        Assert.Contains(leader, disbanded);
        Assert.Contains(second, disbanded);
        Assert.Contains(third, disbanded);
        Assert.Equal(3, store.Writes.Count(write => !write.IsMember));
    }

    /// <summary>Leadership can move to another member of the same roster.</summary>
    [Fact]
    public void Leader_can_be_changed()
    {
        var (registry, _) = DomainTestKit.NewPartyRegistry();
        var leader = DomainTestKit.Key(1);
        var second = DomainTestKit.Key(2);

        registry.TryInvite(DomainTestKit.At(0), leader, second, out _);
        registry.TryAccept(DomainTestKit.At(1), leader, second, out _);

        Assert.True(registry.TryChangeLeader(DomainTestKit.At(2), leader, second, out var failure));
        Assert.Equal(PartyFailure.None, failure);
        Assert.True(registry.TryGetParty(leader, out var party));
        Assert.Equal(second, party.Leader);

        Assert.False(registry.TryChangeLeader(DomainTestKit.At(3), leader, second, out var stale));
        Assert.Equal(PartyFailure.NotLeader, stale);
    }

    /// <summary>An invite expires on its deadline and the target can no longer accept it.</summary>
    [Fact]
    public void Invite_expiry_is_tick_based_and_deterministic()
    {
        var (registry, _) = DomainTestKit.NewPartyRegistry(new PartyRules(4, inviteExpiryTicks: 10, leaderOfflineGraceTicks: 60));
        var leader = DomainTestKit.Key(1);
        var member = DomainTestKit.Key(2);

        Assert.True(registry.TryInvite(DomainTestKit.At(5), leader, member, out _));

        Assert.True(registry.TryAccept(DomainTestKit.At(14), leader, member, out var earlyFailure));
        Assert.Equal(PartyFailure.None, earlyFailure);
    }

    /// <summary>An invite accepted on or after its deadline is rejected.</summary>
    [Fact]
    public void Expired_invite_is_rejected()
    {
        var (registry, _) = DomainTestKit.NewPartyRegistry(new PartyRules(4, inviteExpiryTicks: 10, leaderOfflineGraceTicks: 60));
        var leader = DomainTestKit.Key(1);
        var member = DomainTestKit.Key(2);

        registry.TryInvite(DomainTestKit.At(5), leader, member, out _);

        Assert.False(registry.TryAccept(DomainTestKit.At(15), leader, member, out var failure));
        Assert.Equal(PartyFailure.InviteExpired, failure);
        Assert.Equal(0, registry.PendingInviteCount);

        Assert.False(registry.TryAccept(DomainTestKit.At(16), leader, member, out var goneFailure));
        Assert.Equal(PartyFailure.NoInvite, goneFailure);
    }

    /// <summary>Maintenance removes the invites that passed their deadline.</summary>
    [Fact]
    public void Advance_expires_invites()
    {
        var (registry, _) = DomainTestKit.NewPartyRegistry(new PartyRules(4, inviteExpiryTicks: 10, leaderOfflineGraceTicks: 60));
        var leader = DomainTestKit.Key(1);
        var member = DomainTestKit.Key(2);

        registry.TryInvite(DomainTestKit.At(0), leader, member, out _);
        Assert.Equal(0, registry.Advance(DomainTestKit.At(9)));
        Assert.Equal(1, registry.PendingInviteCount);
        Assert.Equal(1, registry.Advance(DomainTestKit.At(10)));
        Assert.Equal(0, registry.PendingInviteCount);
    }

    /// <summary>A leader offline beyond the grace period dissolves the party; below it, the party survives.</summary>
    [Fact]
    public void Leader_offline_past_grace_dissolves_the_party()
    {
        var (registry, _) = DomainTestKit.NewPartyRegistry(new PartyRules(4, inviteExpiryTicks: 30, leaderOfflineGraceTicks: 5));
        var leader = DomainTestKit.Key(1);
        var second = DomainTestKit.Key(2);
        var third = DomainTestKit.Key(3);
        JoinAll(registry, leader, second, third);

        Assert.True(registry.SetOffline(leader, DomainTestKit.At(10)));

        Assert.Equal(0, registry.Advance(DomainTestKit.At(14)));
        Assert.Equal(1, registry.ActivePartyCount);

        Assert.Equal(1, registry.Advance(DomainTestKit.At(15)));
        Assert.Equal(0, registry.ActivePartyCount);
        Assert.False(registry.TryGetParty(second, out _));
        Assert.False(registry.TryGetParty(leader, out _));

        Assert.Contains(registry.PendingChanges.ToArray(), change =>
            change.Member.Equals(second) && change.Kind == PartyChangeKind.Disbanded);
    }

    /// <summary>A member offline does not dissolve the party, and reconnecting resets the timer.</summary>
    [Fact]
    public void Only_the_leader_offline_timer_dissolves_a_party()
    {
        var (registry, _) = DomainTestKit.NewPartyRegistry(new PartyRules(4, inviteExpiryTicks: 30, leaderOfflineGraceTicks: 5));
        var leader = DomainTestKit.Key(1);
        var second = DomainTestKit.Key(2);
        var third = DomainTestKit.Key(3);
        JoinAll(registry, leader, second, third);

        registry.SetOffline(second, DomainTestKit.At(1));
        Assert.Equal(0, registry.Advance(DomainTestKit.At(100)));
        Assert.Equal(1, registry.ActivePartyCount);

        registry.SetOffline(leader, DomainTestKit.At(100));
        registry.SetOnline(leader);
        Assert.Equal(0, registry.Advance(DomainTestKit.At(200)));
        Assert.Equal(1, registry.ActivePartyCount);
    }

    /// <summary>The party query copies the roster and survives a later dissolution.</summary>
    [Fact]
    public void Party_view_is_an_immutable_copy()
    {
        var registry = DomainTestKit.NewPartyRegistry().Registry;
        var leader = DomainTestKit.Key(1);
        var second = DomainTestKit.Key(2);
        JoinAll(registry, leader, second);

        Assert.True(registry.TryGetParty(second, out var view));
        Assert.Equal(2, registry.CopyPartyMembers(second, stackalloc EntityKey[PartyRegistry.MaxMembers]));

        registry.TryDisband(DomainTestKit.At(2), leader, out _);

        Assert.Equal(2, view.MemberCount);
        Assert.Equal(leader, view.Leader);
        Assert.True(view.Contains(second));
        Assert.False(registry.TryGetParty(second, out _));
    }

    /// <summary>A member of no party copies no roster.</summary>
    [Fact]
    public void Party_query_reports_no_party_for_a_stranger()
    {
        var registry = DomainTestKit.NewPartyRegistry().Registry;
        Span<EntityKey> members = stackalloc EntityKey[PartyRegistry.MaxMembers];

        Assert.False(registry.TryGetParty(DomainTestKit.Key(9), out var view));
        Assert.False(view.Exists);
        Assert.Equal(0, registry.CopyPartyMembers(DomainTestKit.Key(9), members));
    }

    /// <summary>A full award is split equally, with the division remainder dropped.</summary>
    [Fact]
    public void Experience_is_split_equally_with_rounding()
    {
        var members = new[] { DomainTestKit.Key(1), DomainTestKit.Key(2), DomainTestKit.Key(3) };
        Span<long> shares = stackalloc long[3];

        var written = PartyExperienceSplit.Split(100, 100, members, shares);

        Assert.Equal(3, written);
        Assert.Equal(33, shares[0]);
        Assert.Equal(33, shares[1]);
        Assert.Equal(33, shares[2]);

        Assert.Equal(50, PartyExperienceSplit.PartyPool(101, 50));
        Assert.Equal(16, PartyExperienceSplit.ShareOfPool(50, 3));
    }

    /// <summary>A party share percentage of zero disables sharing, and duplicates are ignored.</summary>
    [Fact]
    public void Experience_split_honours_the_share_percentage()
    {
        var members = new[]
        {
            DomainTestKit.Key(1),
            DomainTestKit.Key(1),
            EntityKey.Empty,
            DomainTestKit.Key(2),
        };
        Span<long> shares = stackalloc long[4];

        Assert.Equal(2, PartyExperienceSplit.Split(1000, 0, members, shares));
        Assert.Equal(0, shares[0]);
        Assert.Equal(0, shares[1]);

        var written = PartyExperienceSplit.Split(1000, 100, members, shares);
        Assert.Equal(2, written);
        Assert.Equal(500, shares[0]);
        Assert.Equal(500, shares[1]);
    }

    /// <summary>Adding three members in order gives a deterministic roster and one write per member.</summary>
    private static void JoinAll(PartyRegistry registry, EntityKey leader, params EntityKey[] members)
    {
        for (var index = 0; index < members.Length; index++)
        {
            Assert.True(registry.TryInvite(DomainTestKit.At(0), leader, members[index], out _));
            Assert.True(registry.TryAccept(DomainTestKit.At(1), leader, members[index], out _));
        }
    }
}
