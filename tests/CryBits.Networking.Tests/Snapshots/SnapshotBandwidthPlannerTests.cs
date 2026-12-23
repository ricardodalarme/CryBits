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
        var observer = new FakeObserver { LocalPlayer = Local, Party = [PartyMember] };

        SnapshotDeferralPlan plan = SnapshotBandwidthPlanner.Plan(
            observer,
            candidates,
            new SnapshotBandwidthPolicy(35, 20));

        Assert.Equal([Local, PartyMember, Nearby], plan.Send.Select(static candidate => candidate.Id));
        Assert.Equal([Distant], plan.Deferred.Select(static candidate => candidate.Id));
        Assert.Equal(30, plan.BytesUsed);
        Assert.Equal(35, plan.BudgetBytes);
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
        var observer = new FakeObserver { LocalPlayer = Local, Party = [PartyMember] };

        SnapshotDeferralPlan plan = SnapshotBandwidthPlanner.Plan(
            observer,
            candidates,
            new SnapshotBandwidthPolicy(45, 20));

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
        var observer = new FakeObserver { LocalPlayer = Local };

        SnapshotDeferralPlan plan = SnapshotBandwidthPlanner.Plan(
            observer,
            candidates,
            new SnapshotBandwidthPolicy(10, 10));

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
        var observer = new FakeObserver { LocalPlayer = Local };

        SnapshotDeferralPlan plan = SnapshotBandwidthPlanner.Plan(
            observer,
            candidates,
            new SnapshotBandwidthPolicy(50, 10));

        Assert.Equal([Local], plan.Send.Select(static candidate => candidate.Id));
        Assert.Equal([Nearby], plan.Deferred.Select(static candidate => candidate.Id));
        Assert.Equal(100, plan.BytesUsed);
    }

    [Fact]
    public void Plan_SlowClientUsesTheReducedBudget()
    {
        SnapshotCandidate[] candidates =
        [
            new(Local, SnapshotPriority.LocalPlayer, 10),
            new(PartyMember, SnapshotPriority.Party, 10),
            new(Nearby, SnapshotPriority.Nearby, 10),
        ];
        var observer = new FakeObserver
        {
            LocalPlayer = Local,
            Party = [PartyMember],
            IsSlowClient = true,
        };

        SnapshotDeferralPlan plan = SnapshotBandwidthPlanner.Plan(
            observer,
            candidates,
            new SnapshotBandwidthPolicy(100, 20));

        Assert.Equal([Local, PartyMember], plan.Send.Select(static candidate => candidate.Id));
        Assert.Equal([Nearby], plan.Deferred.Select(static candidate => candidate.Id));
        Assert.Equal(20, plan.BudgetBytes);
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
        var observer = new FakeObserver { LocalPlayer = Local, Party = [PartyMember] };

        SnapshotDeferralPlan first = SnapshotBandwidthPlanner.Plan(
            observer,
            forward,
            new SnapshotBandwidthPolicy(100, 20));
        SnapshotDeferralPlan second = SnapshotBandwidthPlanner.Plan(
            observer,
            reversed,
            new SnapshotBandwidthPolicy(100, 20));

        Assert.Equal(
            first.Send.Select(static candidate => candidate.Id),
            second.Send.Select(static candidate => candidate.Id));
    }

    [Fact]
    public void Plan_DoesNotMutateTheObserverKnownEntitySet()
    {
        var known = new HashSet<WireEntityId> { Local, Nearby };
        var observer = new FakeObserver
        {
            LocalPlayer = Local,
            KnownEntities = known,
        };
        SnapshotCandidate[] candidates =
        [
            new(Local, SnapshotPriority.LocalPlayer, 10),
            new(Nearby, SnapshotPriority.Nearby, 10),
            new(Distant, SnapshotPriority.Normal, 10),
        ];
        WireEntityId[] before = [.. known];

        _ = SnapshotBandwidthPlanner.Plan(observer, candidates, new SnapshotBandwidthPolicy(100, 20));

        Assert.Equal(before, known);
    }

    [Fact]
    public void Plan_WithZeroBudgetStillSendsTheLocalPlayer()
    {
        SnapshotCandidate[] candidates =
        [
            new(Local, SnapshotPriority.LocalPlayer, 10),
            new(Nearby, SnapshotPriority.Nearby, 10),
        ];

        SnapshotDeferralPlan plan = SnapshotBandwidthPlanner.Plan(
            new FakeObserver { LocalPlayer = Local },
            candidates,
            new SnapshotBandwidthPolicy(0, 0));

        Assert.Equal([Local], plan.Send.Select(static candidate => candidate.Id));
        Assert.Single(plan.Deferred);
    }

    [Fact]
    public void Plan_RejectsNegativeCandidateCost()
    {
        SnapshotCandidate[] candidates = [new(Nearby, SnapshotPriority.Nearby, -1)];

        Assert.Throws<ArgumentOutOfRangeException>(() => SnapshotBandwidthPlanner.Plan(
            new FakeObserver { LocalPlayer = Local },
            candidates,
            new SnapshotBandwidthPolicy(10, 10)));
    }

    [Fact]
    public void Plan_RejectsNegativeWaitCount()
    {
        SnapshotCandidate[] candidates = [new(Nearby, SnapshotPriority.Nearby, 10, WaitedSnapshots: -1)];

        Assert.Throws<ArgumentOutOfRangeException>(() => SnapshotBandwidthPlanner.Plan(
            new FakeObserver { LocalPlayer = Local },
            candidates,
            new SnapshotBandwidthPolicy(10, 10)));
    }

    private sealed class FakeObserver : ISnapshotObserver
    {
        public WireEntityId LocalPlayer { get; init; }

        public IReadOnlyCollection<WireEntityId> Party { get; init; } = [];

        public IReadOnlyCollection<WireEntityId> KnownEntities { get; init; } = [];

        public bool IsSlowClient { get; init; }

        public int DistanceChunks(WireEntityId id)
        {
            return id == LocalPlayer ? 0 : 1;
        }
    }
}
