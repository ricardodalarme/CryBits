using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Server.Tests.Registration;
using CryBits.Gameplay.Shared.Party;

namespace CryBits.Gameplay.Server.Tests.Party;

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
        var registry = DomainTestKit.NewPartyRegistry();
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
            change.Member.Equals(member) && change.Leader.Equals(leader) && change.Kind == PartyChangeKind.Invited
        );
        Assert.Contains(registry.PendingChanges.ToArray(), change =>
            change.Member.Equals(member) && change.Kind == PartyChangeKind.Joined
        );
    }

    /// <summary>Declining removes the invitation and records the inviter as the leader.</summary>
    [Fact]
    public void Decline_removes_the_invite_and_records_the_inviter()
    {
        var registry = DomainTestKit.NewPartyRegistry();
        var leader = DomainTestKit.Key(1);
        var target = DomainTestKit.Key(2);

        Assert.True(registry.TryInvite(DomainTestKit.At(0), leader, target, out _));
        Assert.True(registry.TryDecline(DomainTestKit.At(1), target, out var failure));
        Assert.Equal(PartyFailure.None, failure);
        Assert.Equal(0, registry.PendingInviteCount);
        Assert.Equal(0, registry.ActivePartyCount);

        var change = Assert.Single(registry.PendingChanges.ToArray(), candidate =>
            candidate.Kind == PartyChangeKind.Declined
        );
        Assert.Equal(target, change.Member);
        Assert.Equal(leader, change.Leader);

        Assert.False(registry.TryDecline(DomainTestKit.At(2), target, out var second));
        Assert.Equal(PartyFailure.NoInvite, second);
    }

    /// <summary>A member of an existing party cannot be invited into a second one.</summary>
    [Fact]
    public void Duplicate_membership_is_rejected()
    {
        var registry = DomainTestKit.NewPartyRegistry();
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
        var registry = DomainTestKit.NewPartyRegistry(new PartyRules(2, 30, 60));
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
        var registry = DomainTestKit.NewPartyRegistry();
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
        var registry = DomainTestKit.NewPartyRegistry(new PartyRules(4, 30, 60));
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
            change.Member.Equals(second) && change.Kind == PartyChangeKind.LeaderChanged
        );
    }

    /// <summary>A party that would be left with one member is dissolved instead.</summary>
    [Fact]
    public void Leaving_dissolves_a_party_of_two()
    {
        var registry = DomainTestKit.NewPartyRegistry();
        var leader = DomainTestKit.Key(1);
        var member = DomainTestKit.Key(2);

        registry.TryInvite(DomainTestKit.At(0), leader, member, out _);
        registry.TryAccept(DomainTestKit.At(1), leader, member, out _);

        Assert.True(registry.TryLeave(DomainTestKit.At(2), leader, out _));
        Assert.Equal(0, registry.ActivePartyCount);
        Assert.False(registry.TryGetParty(member, out _));

        Assert.Contains(registry.PendingChanges.ToArray(), change =>
            change.Member.Equals(member) && change.Kind == PartyChangeKind.Disbanded
        );
    }

    /// <summary>A kick removes one member and keeps the party for the rest.</summary>
    [Fact]
    public void Kick_removes_the_member()
    {
        var registry = DomainTestKit.NewPartyRegistry();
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
            change.Member.Equals(second) && change.Kind == PartyChangeKind.Kicked
        );
    }

    /// <summary>A non-leader cannot kick, and a leader cannot kick outside the roster.</summary>
    [Fact]
    public void Kick_is_leader_only()
    {
        var registry = DomainTestKit.NewPartyRegistry();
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
        var registry = DomainTestKit.NewPartyRegistry();
        var leader = DomainTestKit.Key(1);
        var second = DomainTestKit.Key(2);
        var third = DomainTestKit.Key(3);
        JoinAll(registry, leader, second, third);

        Assert.True(registry.TryDisband(DomainTestKit.At(2), leader, out var failure));
        Assert.Equal(PartyFailure.None, failure);
        Assert.Equal(0, registry.ActivePartyCount);

        var disbanded = registry
            .PendingChanges.ToArray()
            .Where(change => change.Kind == PartyChangeKind.Disbanded)
            .Select(change => change.Member)
            .ToArray();

        Assert.Equal(3, disbanded.Length);
        Assert.Contains(leader, disbanded);
        Assert.Contains(second, disbanded);
        Assert.Contains(third, disbanded);
    }

    /// <summary>Leadership can move to another member of the same roster.</summary>
    [Fact]
    public void Leader_can_be_changed()
    {
        var registry = DomainTestKit.NewPartyRegistry();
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
        var registry = DomainTestKit.NewPartyRegistry(
            new PartyRules(4, inviteExpiryTicks: 10, leaderOfflineGraceTicks: 60)
        );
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
        var registry = DomainTestKit.NewPartyRegistry(
            new PartyRules(4, inviteExpiryTicks: 10, leaderOfflineGraceTicks: 60)
        );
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
        var registry = DomainTestKit.NewPartyRegistry(
            new PartyRules(4, inviteExpiryTicks: 10, leaderOfflineGraceTicks: 60)
        );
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
        var registry = DomainTestKit.NewPartyRegistry(
            new PartyRules(4, inviteExpiryTicks: 30, leaderOfflineGraceTicks: 5)
        );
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
            change.Member.Equals(second) && change.Kind == PartyChangeKind.Disbanded
        );
    }

    /// <summary>A member offline does not dissolve the party, and reconnecting resets the timer.</summary>
    [Fact]
    public void Only_the_leader_offline_timer_dissolves_a_party()
    {
        var registry = DomainTestKit.NewPartyRegistry(
            new PartyRules(4, inviteExpiryTicks: 30, leaderOfflineGraceTicks: 5)
        );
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
        var registry = DomainTestKit.NewPartyRegistry();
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
        var registry = DomainTestKit.NewPartyRegistry();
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
        var members = new[] { DomainTestKit.Key(1), DomainTestKit.Key(1), EntityKey.Empty, DomainTestKit.Key(2) };
        Span<long> shares = stackalloc long[4];

        Assert.Equal(2, PartyExperienceSplit.Split(1000, 0, members, shares));
        Assert.Equal(0, shares[0]);
        Assert.Equal(0, shares[1]);

        var written = PartyExperienceSplit.Split(1000, 100, members, shares);
        Assert.Equal(2, written);
        Assert.Equal(500, shares[0]);
        Assert.Equal(500, shares[1]);
    }

    /// <summary>Two leaders cannot leave the same target holding two outstanding invites.</summary>
    [Fact]
    public void Invite_collision_is_rejected()
    {
        var registry = DomainTestKit.NewPartyRegistry();
        var firstLeader = DomainTestKit.Key(1);
        var secondLeader = DomainTestKit.Key(2);
        var target = DomainTestKit.Key(3);

        Assert.True(registry.TryInvite(DomainTestKit.At(0), firstLeader, target, out _));

        Assert.False(registry.TryInvite(DomainTestKit.At(0), secondLeader, target, out var failure));
        Assert.Equal(PartyFailure.InvitePending, failure);
        Assert.Equal(1, registry.PendingInviteCount);

        Assert.True(registry.TryAccept(DomainTestKit.At(1), firstLeader, target, out _));
        Assert.True(registry.TryGetParty(target, out var party));
        Assert.Equal(firstLeader, party.Leader);

        // The colliding invite was never recorded, so the target can no longer accept it.
        Assert.False(registry.TryAccept(DomainTestKit.At(2), secondLeader, target, out var acceptFailure));
        Assert.Equal(PartyFailure.NoInvite, acceptFailure);
    }

    /// <summary>The drain keeps the facts that did not fit into a short destination buffer.</summary>
    [Fact]
    public void Drain_keeps_the_facts_that_do_not_fit()
    {
        var registry = DomainTestKit.NewPartyRegistry();
        var leader = DomainTestKit.Key(1);
        var member = DomainTestKit.Key(2);

        registry.TryInvite(DomainTestKit.At(0), leader, member, out _);
        registry.TryAccept(DomainTestKit.At(1), leader, member, out _);

        Assert.Equal(3, registry.PendingChangeCount);

        Span<PartyChangeFact> small = stackalloc PartyChangeFact[2];
        Assert.Equal(2, registry.DrainPendingChanges(small));
        Assert.Equal(1, registry.PendingChangeCount);

        Span<PartyChangeFact> rest = stackalloc PartyChangeFact[2];
        Assert.Equal(1, registry.DrainPendingChanges(rest));
        Assert.Equal(0, registry.PendingChangeCount);
        Assert.Equal(0, registry.DroppedChangeCount);

        // The retained fact is the last one recorded, not an arbitrary one.
        Assert.Equal(PartyChangeKind.Joined, rest[0].Kind);
        Assert.Equal(member, rest[0].Member);
    }

    /// <summary>The change ring holds a worst-case tick: every party dissolving at full size.</summary>
    [Fact]
    public void Change_capacity_covers_a_full_roster_dissolve()
    {
        Assert.True(PartyRegistry.ChangeCapacity >= PartyRegistry.PartyCapacity * PartyRegistry.MaxMembers);
    }

    /// <summary>Dissolving every full party in one tick records every disband fact without a drop.</summary>
    [Fact]
    public void Mass_disband_keeps_every_fact_in_one_tick()
    {
        var registry = DomainTestKit.NewPartyRegistry(new PartyRules(PartyRegistry.MaxMembers, 30, 60));

        for (var partyIndex = 0; partyIndex < PartyRegistry.PartyCapacity; partyIndex++)
        {
            var baseKey = (partyIndex * PartyRegistry.MaxMembers) + 1;
            var members = new EntityKey[PartyRegistry.MaxMembers - 1];
            for (var memberIndex = 0; memberIndex < members.Length; memberIndex++)
            {
                members[memberIndex] = DomainTestKit.Key(baseKey + memberIndex + 1);
            }

            Assert.True(registry.Restore(new PartyId((ulong)(partyIndex + 1)), DomainTestKit.Key(baseKey), members));
        }

        Assert.Equal(PartyRegistry.PartyCapacity, registry.ActivePartyCount);
        Assert.Equal(0, registry.PendingChangeCount);

        for (var partyIndex = 0; partyIndex < PartyRegistry.PartyCapacity; partyIndex++)
        {
            var leader = DomainTestKit.Key((partyIndex * PartyRegistry.MaxMembers) + 1);
            Assert.True(registry.TryDisband(DomainTestKit.At(1), leader, out var failure));
            Assert.Equal(PartyFailure.None, failure);
        }

        var expected = PartyRegistry.PartyCapacity * PartyRegistry.MaxMembers;
        Assert.Equal(expected, registry.PendingChangeCount);
        Assert.Equal(0, registry.DroppedChangeCount);

        Span<PartyChangeFact> drained = stackalloc PartyChangeFact[PartyRegistry.ChangeCapacity];
        Assert.Equal(expected, registry.DrainPendingChanges(drained));
        for (var index = 0; index < expected; index++)
        {
            Assert.Equal(PartyChangeKind.Disbanded, drained[index].Kind);
        }

        Assert.Equal(0, registry.PendingChangeCount);
        Assert.Equal(0, registry.DroppedChangeCount);
    }

    /// <summary>A full change ring drops the oldest facts and counts every dropped one.</summary>
    [Fact]
    public void Change_ring_overflow_is_counted()
    {
        var registry = DomainTestKit.NewPartyRegistry();
        var leader = DomainTestKit.Key(1);
        var member = DomainTestKit.Key(2);
        JoinAll(registry, leader, member);

        var currentLeader = leader;
        var changes = PartyRegistry.ChangeCapacity + 10;
        for (var index = 0; index < changes; index++)
        {
            var next = currentLeader.Equals(leader) ? member : leader;
            Assert.True(registry.TryChangeLeader(DomainTestKit.At(2 + index), currentLeader, next, out _));
            currentLeader = next;
        }

        Assert.Equal(PartyRegistry.ChangeCapacity, registry.PendingChangeCount);
        Assert.Equal(3 + changes - PartyRegistry.ChangeCapacity, registry.DroppedChangeCount);

        Span<PartyChangeFact> drained = stackalloc PartyChangeFact[PartyRegistry.ChangeCapacity];
        Assert.Equal(PartyRegistry.ChangeCapacity, registry.DrainPendingChanges(drained));
        Assert.Equal(0, registry.PendingChangeCount);
    }

    /// <summary>Creating a party records the leader's join before the accepting member's.</summary>
    [Fact]
    public void Party_creation_records_the_leader_fact()
    {
        var registry = DomainTestKit.NewPartyRegistry();
        var leader = DomainTestKit.Key(1);
        var member = DomainTestKit.Key(2);

        registry.TryInvite(DomainTestKit.At(0), leader, member, out _);
        registry.TryAccept(DomainTestKit.At(1), leader, member, out _);

        var facts = registry.PendingChanges.ToArray();
        var leaderIndex = Array.FindIndex(facts, fact =>
            fact.Member.Equals(leader) && fact.Kind == PartyChangeKind.Joined
        );
        var memberIndex = Array.FindIndex(facts, fact =>
            fact.Member.Equals(member) && fact.Kind == PartyChangeKind.Joined
        );

        Assert.True(leaderIndex >= 0);
        Assert.True(memberIndex > leaderIndex);
        Assert.Equal(facts[leaderIndex].Party, facts[memberIndex].Party);
    }

    /// <summary>A party can be read by identity so the remaining members can be notified.</summary>
    [Fact]
    public void Party_can_be_read_by_identity()
    {
        var registry = DomainTestKit.NewPartyRegistry(new PartyRules(4, 30, 60));
        var first = DomainTestKit.Key(1);
        var second = DomainTestKit.Key(2);
        var third = DomainTestKit.Key(3);
        JoinAll(registry, first, second, third);

        Assert.True(registry.TryGetParty(second, out var before));
        Assert.True(registry.TryGetParty(before.Id, out var byId));
        Assert.Equal(before.Id, byId.Id);
        Assert.Equal(3, byId.MemberCount);

        registry.TryLeave(DomainTestKit.At(2), first, out _);

        Assert.True(registry.TryGetParty(before.Id, out var afterLeave));
        Assert.Equal(second, afterLeave.Leader);
        Assert.Equal(2, afterLeave.MemberCount);
        Assert.False(afterLeave.Contains(first));

        registry.TryDisband(DomainTestKit.At(3), second, out _);
        Assert.False(registry.TryGetParty(before.Id, out _));
    }

    /// <summary>A saved registry reads back to the same text; a text that cannot be read changes nothing.</summary>
    [Fact]
    public void Saved_parties_read_back_and_bad_text_is_refused()
    {
        var saved = DomainTestKit.NewPartyRegistry();
        Assert.True(saved.TryInvite(new(1), DomainTestKit.Key(1), DomainTestKit.Key(2), out _));
        Assert.True(saved.TryAccept(new(2), DomainTestKit.Key(1), DomainTestKit.Key(2), out _));

        var read = DomainTestKit.NewPartyRegistry();
        Assert.True(read.TryRead(saved.Write()));
        Assert.Equal(saved.Write(), read.Write());
        Assert.Equal(0, read.PendingChangeCount);

        Assert.False(read.TryRead("{not json"));
        Assert.False(read.TryRead("{}"));
        Assert.Equal(saved.Write(), read.Write());
    }

    /// <summary>A durable roster can be restored without producing a transition fact.</summary>
    [Fact]
    public void Restore_rebuilds_a_durable_roster()
    {
        var registry = DomainTestKit.NewPartyRegistry(new PartyRules(4, 30, 60));
        var party = new PartyId(42);
        var leader = DomainTestKit.Key(1);
        var second = DomainTestKit.Key(2);
        var third = DomainTestKit.Key(3);

        Assert.True(registry.Restore(party, leader, [leader, second, third]));

        Assert.True(registry.TryGetParty(party, out var view));
        Assert.Equal(party, view.Id);
        Assert.Equal(leader, view.Leader);
        Assert.Equal(3, view.MemberCount);
        Assert.Equal(0, registry.PendingChangeCount);

        Assert.False(registry.Restore(party, leader, [second]));
        Assert.False(registry.Restore(new PartyId(43), leader, [second]));
        Assert.False(registry.Restore(new PartyId(44), DomainTestKit.Key(9), [leader]));
    }

    /// <summary>Declining an expired invite reports expiry and records no decline.</summary>
    [Fact]
    public void Declining_an_expired_invite_reports_expiry()
    {
        var registry = DomainTestKit.NewPartyRegistry(
            new PartyRules(4, inviteExpiryTicks: 10, leaderOfflineGraceTicks: 60)
        );
        var leader = DomainTestKit.Key(1);
        var member = DomainTestKit.Key(2);

        Assert.True(registry.TryInvite(DomainTestKit.At(0), leader, member, out _));
        Assert.False(registry.TryDecline(DomainTestKit.At(10), member, out var failure));
        Assert.Equal(PartyFailure.InviteExpired, failure);
        Assert.Equal(0, registry.PendingInviteCount);
        Assert.DoesNotContain(registry.PendingChanges.ToArray(), change => change.Kind == PartyChangeKind.Declined);
    }

    /// <summary>Clear is a change: the revision stays monotonic so cached observers refresh.</summary>
    [Fact]
    public void Clear_keeps_the_revision_monotonic()
    {
        var registry = DomainTestKit.NewPartyRegistry();
        var leader = DomainTestKit.Key(1);
        var member = DomainTestKit.Key(2);

        JoinAll(registry, leader, member);
        var before = registry.Revision;
        Assert.True(before > 0);

        registry.Clear();
        Assert.True(registry.Revision > before);
        Assert.Equal(0, registry.ActivePartyCount);
        Assert.Equal(0, registry.PendingChangeCount);

        var cleared = registry.Revision;
        registry.Clear();
        Assert.True(registry.Revision > cleared);
    }

    /// <summary>The default party size is three members.</summary>
    [Fact]
    public void Default_size_is_three()
    {
        Assert.Equal(3, PartyRules.Default.SizeLimit);

        var registry = DomainTestKit.NewPartyRegistry();
        var leader = DomainTestKit.Key(1);
        var second = DomainTestKit.Key(2);
        var third = DomainTestKit.Key(3);
        var fourth = DomainTestKit.Key(4);

        JoinAll(registry, leader, second, third);

        Assert.False(registry.TryInvite(DomainTestKit.At(2), leader, fourth, out var failure));
        Assert.Equal(PartyFailure.PartyFull, failure);
    }

    /// <summary>Party identities are deterministic for a seed and a membership sequence.</summary>
    [Fact]
    public void Party_ids_are_deterministic()
    {
        var first = DomainTestKit.NewPartyRegistry();
        var sameSeed = DomainTestKit.NewPartyRegistry();
        var otherSeed = DomainTestKit.NewPartyRegistry(idSeed: 99);
        var leader = DomainTestKit.Key(1);
        var member = DomainTestKit.Key(2);

        JoinAll(first, leader, member);
        JoinAll(sameSeed, leader, member);
        JoinAll(otherSeed, leader, member);

        Assert.True(first.TryGetParty(member, out var firstView));
        Assert.True(sameSeed.TryGetParty(member, out var sameSeedView));
        Assert.True(otherSeed.TryGetParty(member, out var otherSeedView));

        Assert.Equal(firstView.Id, sameSeedView.Id);
        Assert.NotEqual(firstView.Id, otherSeedView.Id);
    }

    /// <summary>Draining every tick never drops a fact.</summary>
    [Fact]
    public void Drain_every_tick_drops_nothing()
    {
        var registry = DomainTestKit.NewPartyRegistry();
        Span<PartyChangeFact> buffer = stackalloc PartyChangeFact[PartyRegistry.ChangeCapacity];

        for (var tick = 0; tick < 10; tick++)
        {
            var leader = DomainTestKit.Key((tick * 2) + 1);
            var member = DomainTestKit.Key((tick * 2) + 2);
            JoinAll(registry, leader, member);
            Assert.Equal(3, registry.DrainPendingChanges(buffer));
        }

        Assert.Equal(0, registry.DroppedChangeCount);
        Assert.Equal(0, registry.PendingChangeCount);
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

    [Fact]
    public void A_saved_party_still_names_its_members_after_a_restart()
    {
        var (leader, member) = (DomainTestKit.Key(1), DomainTestKit.Key(2));
        var before = new PartyRegistry(PartyRules.Default);
        Assert.True(before.Restore(new PartyId(1), leader, [leader, member]));
        before.Remember(member, FixedString64.From("Bruna"));
        var after = new PartyRegistry(PartyRules.Default);

        Assert.True(after.TryRead(before.Write()));

        Assert.Equal("Bruna", after.NameOf(member).ToString());
        Assert.True(after.NameOf(leader).IsEmpty);
    }
}
