using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Snapshots;
using CryBits.Server.Replication.Interest;
using CryBits.Server.Replication.Snapshots;

namespace CryBits.Server.Tests.Replication.Interest;

/// <summary>
/// Verifies the bandwidth budget, visible local player and party aliases, distance reporting, and the
/// unknown-alias protocol error.
/// </summary>
public sealed class ObserverInterestTests
{
    private static readonly SessionId Session = InterestTestKit.NewSession();

    /// <summary>The budget is the policy budget, reduced for a slow client.</summary>
    [Fact]
    public void The_bandwidth_budget_follows_the_policy_and_slow_client_state()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager(new InterestPolicy(budget: new SnapshotBandwidthPolicy(1000, 200)));
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        Assert.Equal(1000, observer.Budget.MaxSnapshotBytes);
        Assert.Equal(200, observer.Budget.SlowClientBytes);
        Assert.Equal(1000, observer.EffectiveBudgetBytes);
        Assert.False(observer.IsSlowClient);

        manager.SetSlowClient(Session, true);

        Assert.True(observer.IsSlowClient);
        Assert.Equal(200, observer.EffectiveBudgetBytes);
    }

    /// <summary>The local player and party members expose aliases once they are visible.</summary>
    [Fact]
    public void The_local_player_and_party_expose_visible_aliases()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);

        var localPlayer = InterestTestKit.Spawn(zone, 5, 5);
        var partyMember = InterestTestKit.Spawn(zone, 101, 5);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, localPlayer);
        manager.SetParty(Session, [InterestTestKit.KeyOf(zone, partyMember)]);

        _ = InterestTestKit.Query(manager, Session);

        Assert.True(observer.Aliases.TryGetAlias(localPlayer, out var localAlias));
        Assert.Equal(localAlias, observer.LocalPlayer);
        Assert.True(observer.Aliases.TryGetAlias(partyMember, out var partyAlias));
        Assert.Equal([partyAlias], observer.Party);
        Assert.Contains(partyAlias, observer.AssignedAliases);
        Assert.Equal(2, observer.AssignedAliases.Count);
    }

    /// <summary>An invisible local player reports the explicit none alias.</summary>
    [Fact]
    public void An_invisible_local_player_reports_none()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var localPlayer = InterestTestKit.Spawn(zone, 500, 500);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, localPlayer);

        _ = InterestTestKit.Query(manager, Session);

        Assert.Equal(WireEntityId.None, observer.LocalPlayer);
        Assert.True(observer.LocalPlayer.IsNone);
    }

    /// <summary>Chunk distance is measured from the observer's own chunk.</summary>
    [Fact]
    public void Distance_is_measured_in_chunks()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);

        var sameChunk = InterestTestKit.Spawn(zone, 5, 5);
        var twoChunksAway = InterestTestKit.Spawn(zone, (2 * ChunkCoord.SizeInTiles) + 1, 5);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        _ = InterestTestKit.Query(manager, Session);

        Assert.True(observer.Aliases.TryGetAlias(sameChunk, out var sameAlias));
        Assert.True(observer.Aliases.TryGetAlias(twoChunksAway, out var farAlias));
        Assert.Equal(0, observer.DistanceChunks(sameAlias));
        Assert.Equal(2, observer.DistanceChunks(farAlias));
        Assert.Equal(int.MaxValue, observer.DistanceChunks(new WireEntityId(99)));
    }

    /// <summary>Reading an alias the table never bound is a protocol error.</summary>
    [Fact]
    public void Resolving_an_unknown_alias_throws_the_protocol_error()
    {
        var zone = InterestTestKit.NewZone(InterestTestKit.ZoneAId);
        var manager = new InterestManager();
        _ = manager.RegisterZone(zone);
        var observer = InterestTestKit.Observe(manager, zone, Session, 10, 10, EntityHandle.None);

        var exception = Assert.Throws<UnknownAliasException>(() => observer.Aliases.Resolve(new WireEntityId(1)));
        Assert.Equal(SnapshotErrorCode.UnknownAlias, exception.ErrorCode);
    }
}
