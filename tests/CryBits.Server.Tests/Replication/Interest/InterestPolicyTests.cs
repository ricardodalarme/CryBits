using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Snapshots;
using CryBits.Server.Replication.Interest;

namespace CryBits.Server.Tests.Replication.Interest;

/// <summary>
/// Verifies policy and chunk-math validation: radius bounds, zero radius, empty rings, overflow, and
/// the immutability of the alias budget.
/// </summary>
public sealed class InterestPolicyTests
{
    private static readonly SessionId Session = InterestTestKit.NewSession();

    /// <summary>A zero radius observes exactly the observer's own chunk.</summary>
    [Fact]
    public void A_zero_radius_observes_one_chunk()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        manager.SetPolicy(new InterestPolicy(radiusChunks: 0));
        _ = InterestTestKit.Query(manager, Session);

        Assert.Equal(1, observer.BaseChunkCount);
        Assert.Equal(new ChunkCoord(0, 0), observer.BaseChunks[0]);
        Assert.Equal(8, observer.PartyChunkCount);
    }

    /// <summary>An inner radius equal to the outer radius produces an empty ring.</summary>
    [Fact]
    public void An_empty_ring_writes_nothing()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        manager.SetPolicy(new InterestPolicy(radiusChunks: 2, party: new PartyVisibilityPolicy(true, 0)));
        _ = InterestTestKit.Query(manager, Session);

        Assert.Equal(0, observer.PartyChunkCount);
        Assert.Equal(0, observer.Policy.PartyRingCount);
    }

    /// <summary>A square that cannot be represented is rejected at construction.</summary>
    [Fact]
    public void An_oversized_radius_is_rejected()
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new InterestPolicy(radiusChunks: InterestPolicy.MaxRadiusChunks + 1)
        );
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new InterestPolicy(radiusChunks: -1));
    }

    /// <summary>A party extension beyond the bound is rejected.</summary>
    [Fact]
    public void An_oversized_party_extension_is_rejected()
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new PartyVisibilityPolicy(true, PartyVisibilityPolicy.MaxExtensionChunks + 1)
        );
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => new PartyVisibilityPolicy(true, -1));
    }

    /// <summary>Negative budgets are rejected at construction.</summary>
    [Fact]
    public void Negative_budgets_are_rejected()
    {
        _ = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new InterestPolicy(budget: new SnapshotBandwidthPolicy(-1, 0))
        );
        _ = Assert.Throws<ArgumentOutOfRangeException>(() =>
            new InterestPolicy(budget: new SnapshotBandwidthPolicy(10, -1))
        );
    }

    /// <summary>Chunk math reports overflow instead of wrapping.</summary>
    [Fact]
    public void Chunk_math_reports_overflow()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var interest = new ZoneInterest(zone);

        _ = Assert.Throws<OverflowException>(() =>
            interest.ComputeVisibleChunks(InterestTestKit.Place(10, 10), int.MaxValue, [])
        );
        _ = Assert.Throws<ArgumentOutOfRangeException>(() =>
            interest.ComputeVisibleChunks(InterestTestKit.Place(10, 10), -1, [])
        );
    }

    /// <summary>The alias budget is fixed at registration and never follows a policy.</summary>
    [Fact]
    public void The_alias_budget_is_fixed_at_registration()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None, 3);

        manager.SetPolicy(new InterestPolicy(radiusChunks: 1));
        manager.SetPolicy(new InterestPolicy(radiusChunks: 2));
        manager.SetZonePolicy(zone.Id, new InterestPolicy(radiusChunks: 0));
        _ = InterestTestKit.Query(manager, Session);

        Assert.Equal(3, observer.Aliases.Capacity);
        Assert.Equal(3, observer.Aliases.Remaining);
    }

    /// <summary>A non-positive alias capacity is rejected at registration.</summary>
    [Fact]
    public void A_non_positive_alias_capacity_is_rejected()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);

        _ = Assert.Throws<ArgumentOutOfRangeException>(() =>
            manager.RegisterObserver(Session, zone.Id, EntityHandle.None, InterestTestKit.Place(10, 10), 0)
        );
    }

    /// <summary>Policies compare by value and do not carry the alias budget.</summary>
    [Fact]
    public void Policies_compare_by_value_without_the_alias_budget()
    {
        Assert.Equal(new InterestPolicy(), new InterestPolicy());
        Assert.NotEqual(new InterestPolicy(radiusChunks: 1), new InterestPolicy(radiusChunks: 2));
        Assert.Equal(
            new InterestPolicy(party: PartyVisibilityPolicy.Disabled),
            new InterestPolicy(party: new PartyVisibilityPolicy(false, 5))
        );
        Assert.Equal(
            new InterestPolicy(budget: new SnapshotBandwidthPolicy(1, 2)),
            new InterestPolicy(budget: new SnapshotBandwidthPolicy(1, 2))
        );
    }
}
