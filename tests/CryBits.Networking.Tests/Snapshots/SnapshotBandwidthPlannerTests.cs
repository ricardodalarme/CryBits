using CryBits.Core.Ids;
using CryBits.Networking.Snapshots;

namespace CryBits.Networking.Tests.Snapshots;

/// <summary>Bandwidth and deferral policy behavior.</summary>
public sealed class SnapshotBandwidthPlannerTests
{
    private static readonly WireEntityId Local = new(1);
    private static readonly WireEntityId Target = new(2);
    private static readonly WireEntityId PartyMember = new(3);
    private static readonly WireEntityId Nearby = new(4);
    private static readonly WireEntityId Distant = new(5);

    [Fact]
    public void Plan_SendsInPriorityOrderAndDefersTheRest()
    {
        SnapshotCandidate[] candidates =
        [
            new(Distant, SnapshotPriority.Normal, 10),
            new(Nearby, SnapshotPriority.Nearby, 10),
            new(PartyMember, SnapshotPriority.Party, 10),
            new(Local, SnapshotPriority.LocalPlayer, 10),
        ];

        var plan = Run(candidates, 35);

        Assert.Equal([Local, PartyMember, Nearby], plan.Send.Select(static candidate => candidate.Id));
        Assert.Equal([Distant], plan.Deferred.Select(static candidate => candidate.Id));
        Assert.Equal(30, plan.BytesUsed);
    }

    [Fact]
    public void Plan_SendsTheTargetBeforePartyAndNearbyWork()
    {
        SnapshotCandidate[] candidates =
        [
            new(Distant, SnapshotPriority.Normal, 10),
            new(Nearby, SnapshotPriority.Nearby, 10),
            new(PartyMember, SnapshotPriority.Party, 10),
            new(Target, SnapshotPriority.Target, 10),
            new(Local, SnapshotPriority.LocalPlayer, 10),
        ];

        var plan = Run(candidates, 45);

        Assert.Equal([Local, Target, PartyMember, Nearby], plan.Send.Select(static candidate => candidate.Id));
        Assert.Equal([Distant], plan.Deferred.Select(static candidate => candidate.Id));
    }

    [Fact]
    public void Plan_PrefersTheLongestWaitingCandidateAmongEqualPriorities()
    {
        var older = new WireEntityId(9);
        var newer = new WireEntityId(3);
        SnapshotCandidate[] candidates =
        [
            new(newer, SnapshotPriority.Nearby, 10, WaitedSnapshots: 1),
            new(older, SnapshotPriority.Nearby, 10, WaitedSnapshots: 3),
        ];

        var plan = Run(candidates, 10);

        Assert.Equal([older], plan.Send.Select(static candidate => candidate.Id));
        Assert.Equal([newer], plan.Deferred.Select(static candidate => candidate.Id));
    }

    [Fact]
    public void Plan_NeverStarvesTheLocalPlayer()
    {
        SnapshotCandidate[] candidates =
        [
            new(Local, SnapshotPriority.LocalPlayer, 100),
            new(Nearby, SnapshotPriority.Nearby, 10),
        ];

        var plan = Run(candidates, 50);

        Assert.Equal([Local], plan.Send.Select(static candidate => candidate.Id));
        Assert.Equal([Nearby], plan.Deferred.Select(static candidate => candidate.Id));
        Assert.Equal(100, plan.BytesUsed);
    }

    [Fact]
    public void Plan_IsDeterministicAcrossInputOrder()
    {
        SnapshotCandidate[] forward =
        [
            new(Local, SnapshotPriority.LocalPlayer, 10),
            new(PartyMember, SnapshotPriority.Party, 10),
            new(Nearby, SnapshotPriority.Nearby, 10),
        ];
        SnapshotCandidate[] reversed = [.. forward.Reverse()];

        var first = Run(forward, 100);
        var second = Run(reversed, 100);

        Assert.Equal(
            first.Send.Select(static candidate => candidate.Id),
            second.Send.Select(static candidate => candidate.Id)
        );
    }

    [Fact]
    public void Plan_WithZeroBudgetStillSendsTheLocalPlayer()
    {
        SnapshotCandidate[] candidates =
        [
            new(Local, SnapshotPriority.LocalPlayer, 10),
            new(Nearby, SnapshotPriority.Nearby, 10),
        ];

        var plan = Run(candidates, 0);

        Assert.Equal([Local], plan.Send.Select(static candidate => candidate.Id));
        Assert.Single(plan.Deferred);
    }

    [Fact]
    public void Plan_RejectsNegativeCandidateCost()
    {
        SnapshotCandidate[] candidates = [new(Nearby, SnapshotPriority.Nearby, -1)];

        Assert.Throws<ArgumentOutOfRangeException>(() => Run(candidates, 10));
    }

    [Fact]
    public void Plan_RejectsNegativeWaitCount()
    {
        SnapshotCandidate[] candidates = [new(Nearby, SnapshotPriority.Nearby, 10, WaitedSnapshots: -1)];

        Assert.Throws<ArgumentOutOfRangeException>(() => Run(candidates, 10));
    }

    private static Plan Run(SnapshotCandidate[] candidates, int budget)
    {
        var selected = new bool[candidates.Length];
        var order = new int[candidates.Length];
        var used = SnapshotBandwidthPlanner.Select(candidates, budget, new ulong[candidates.Length], order, selected);
        return new Plan(
            [.. order.Where(i => selected[i]).Select(i => candidates[i])],
            [.. order.Where(i => !selected[i]).Select(i => candidates[i])],
            used
        );
    }

    private sealed record Plan(SnapshotCandidate[] Send, SnapshotCandidate[] Deferred, int BytesUsed);
}
