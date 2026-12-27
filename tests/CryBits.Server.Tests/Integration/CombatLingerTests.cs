using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Party;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Vitals;
using CryBits.Server.Sessions;

namespace CryBits.Server.Tests.Integration;

/// <summary>
/// Verifies that disconnecting during combat keeps the character in the world until combat ends, and that
/// reconnecting before then returns the player to the same live entity.
/// </summary>
public sealed class CombatLingerTests
{
    [Fact]
    public async Task Disconnecting_in_combat_keeps_character_in_world_until_combat_ends()
    {
        await using var harness = new OnlineServerHarness();
        CancellationToken ct = TestContext.Current.CancellationToken;

        SessionActor actor = await harness.CompleteHandshakeAsync(ct);
        EntityHandle handle = actor.SpawnHandle;
        Assert.True(harness.Zone.World.Entities.IsAlive(handle));

        // Put the character in combat on the current tick (CombatSeconds default is 10s = 300 ticks at 30 Hz).
        Assert.Equal(10, harness.Zone.Content.Rules.FairPlay.CombatSeconds);
        Assert.True(harness.Zone.World.Has<AttackState>(handle));
        var beforeTick = harness.Tick();
        using (var write = harness.Zone.World.Write<AttackState>(handle))
        {
            write.Value = write.Value with { FightUntilTick = beforeTick.Tick.Value + 300 };
        }

        // Disconnect the session while in combat.
        actor.RequestAbort(SessionCloseReason.ClientRequest);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!actor.HasDisconnected && DateTime.UtcNow < deadline)
        {
            await Task.Delay(5, ct);
        }

        Assert.True(actor.HasDisconnected);
        var afterDisconnect = harness.Tick();

        // The character stays alive in the zone while combat is active.
        Assert.True(
            harness.Zone.World.Entities.IsAlive(handle),
            $"Expected handle {handle} alive at tick {afterDisconnect.Tick.Value} (fightFrom={beforeTick.Tick.Value}, combatSeconds={harness.Zone.Content.Rules.FairPlay.CombatSeconds})");

        // Advance past the 10-second combat window (300 ticks).
        for (int step = 0; step < 305; step++)
        {
            harness.Tick();
        }

        // Once combat ends, the lingering character is despawned.
        Assert.False(harness.Zone.World.Entities.IsAlive(handle));
    }

    [Fact]
    public async Task Reconnecting_during_combat_returns_to_the_same_live_character()
    {
        await using var harness = new OnlineServerHarness();
        CancellationToken ct = TestContext.Current.CancellationToken;

        SessionActor first = await harness.CompleteHandshakeAsync(ct);
        EntityHandle originalHandle = first.SpawnHandle;
        Assert.True(harness.Zone.World.Entities.IsAlive(originalHandle));

        var beforeTick = harness.Tick();
        using (var write = harness.Zone.World.Write<AttackState>(originalHandle))
        {
            write.Value = write.Value with { FightUntilTick = beforeTick.Tick.Value + 300 };
        }

        // Drop the first connection while in combat.
        Assert.True(first.TryEnqueue(new SessionMessage.Disconnect(SessionCloseReason.ClientRequest)));
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!first.HasDisconnected && DateTime.UtcNow < deadline)
        {
            await Task.Delay(5, ct);
        }

        Assert.True(first.HasDisconnected);
        harness.Tick();
        Assert.True(harness.Zone.World.Entities.IsAlive(originalHandle));

        // Reconnect before combat ends: the new session reattaches to the same live entity handle.
        SessionActor second = await harness.CompleteHandshakeAsync(ct);
        Assert.Equal(SessionState.Active, second.State);
        Assert.Equal(originalHandle, second.SpawnHandle);
        Assert.True(harness.Zone.World.Entities.IsAlive(originalHandle));
    }

    [Fact]
    public async Task What_happens_to_a_lingering_character_is_saved()
    {
        await using var harness = new OnlineServerHarness();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (handle, _) = await DisconnectInCombatAsync(harness, ct);

        using (var write = harness.Zone.World.Write<VitalPools>(handle))
        {
            write.Value = write.Value with { Hp = 7 };
        }

        for (var step = 0; step < 305; step++)
        {
            harness.Tick();
        }

        Assert.False(harness.Zone.World.Entities.IsAlive(handle));
        Assert.True(await harness.Persistence.Scheduler.FlushAsync(cancellationToken: ct));
        Assert.Equal(7, harness.CharactersRepository.Characters[harness.Character.Id].State.Vitals.Hp);
    }

    [Fact]
    public async Task A_server_stop_saves_a_lingering_character()
    {
        await using var harness = new OnlineServerHarness();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (handle, _) = await DisconnectInCombatAsync(harness, ct);

        using (var write = harness.Zone.World.Write<VitalPools>(handle))
        {
            write.Value = write.Value with { Hp = 9 };
        }

        harness.Tick();
        await harness.Host.ReleaseSessionsAsync(ct);

        Assert.True(await harness.Persistence.Scheduler.FlushAsync(cancellationToken: ct));
        Assert.Equal(9, harness.CharactersRepository.Characters[harness.Character.Id].State.Vitals.Hp);
    }

    [Fact]
    public async Task A_lingering_party_leader_is_still_present_in_the_party()
    {
        await using var harness = new OnlineServerHarness();
        CancellationToken ct = TestContext.Current.CancellationToken;
        harness.SeedParty(harness.Character.Id, Guid.CreateVersion7());
        var (handle, _) = await DisconnectInCombatAsync(harness, ct);
        var key = harness.Zone.World.Entities.Key(handle);
        using (var write = harness.Zone.World.Write<AttackState>(handle))
        {
            write.Value = write.Value with { FightUntilTick = long.MaxValue };
        }

        harness.Tick();
        Assert.True(harness.Parties.TryGetParty(key, out _));
        var later = new Tick(PartyRules.DefaultLeaderOfflineGraceTicks * 10);
        harness.Parties.Advance(later);

        // A leader marked offline would lose the party here, and with it the protection between members.
        Assert.True(harness.Parties.TryGetParty(key, out _));
    }

    [Fact]
    public async Task A_slow_login_returns_to_the_live_character_and_not_the_stored_copy()
    {
        await using var harness = new OnlineServerHarness();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (handle, _) = await DisconnectInCombatAsync(harness, ct);
        using (var write = harness.Zone.World.Write<VitalPools>(handle))
        {
            write.Value = write.Value with { Hp = 7 };
        }

        harness.Tick();

        // Loading outlasts the fight, as a client may take up to 45 seconds to enter.
        SessionActor second = await harness.CompleteHandshakeAsync(ct, whileLoading: () =>
        {
            for (var step = 0; step < 420; step++)
            {
                harness.Tick();
            }
        });

        Assert.Equal(SessionState.Active, second.State);
        Assert.Equal(handle, second.SpawnHandle);
        Assert.Equal(7, harness.Zone.World.Read<VitalPools>(second.SpawnHandle).Hp);
    }

    [Fact]
    public async Task A_login_that_is_given_up_lets_the_lingering_character_leave()
    {
        await using var harness = new OnlineServerHarness();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var (handle, _) = await DisconnectInCombatAsync(harness, ct);

        SessionActor second = await harness.CompleteHandshakeAsync(
            ct,
            tickAfterReady: false,
            waitForSpawnTicket: false);
        second.RequestAbort(SessionCloseReason.ClientRequest);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (harness.Claims.IsClaimed(harness.Character.Id) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(5, ct);
        }

        for (var step = 0; step < 305; step++)
        {
            harness.Tick();
        }

        Assert.False(harness.Zone.World.Entities.IsAlive(handle));
    }

    [Fact]
    public async Task A_lingering_character_cannot_be_deleted()
    {
        await using var harness = new OnlineServerHarness();
        CancellationToken ct = TestContext.Current.CancellationToken;
        _ = await DisconnectInCombatAsync(harness, ct);

        var deleted = await harness.Characters.DeleteAsync(harness.Account.Id, harness.Character.Id, ct);

        Assert.True(deleted.IsFailure);
        Assert.True(harness.CharactersRepository.Characters.ContainsKey(harness.Character.Id));
    }

    [Fact]
    public async Task A_deleted_character_leaves_its_party()
    {
        await using var harness = new OnlineServerHarness();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var other = Guid.NewGuid();
        harness.SeedParty(other, harness.Character.Id);
        harness.Tick();

        var deleted = await harness.Characters.DeleteAsync(harness.Account.Id, harness.Character.Id, ct);
        harness.Tick();

        Assert.True(deleted.IsSuccess);
        Assert.False(harness.Parties.TryGetParty(new EntityKey(harness.Character.Id), out _));
        Assert.False(harness.Parties.TryGetParty(new EntityKey(other), out _));
    }

    [Fact]
    public async Task The_party_keeps_the_name_of_a_member_it_has_seen()
    {
        await using var harness = new OnlineServerHarness();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var key = new EntityKey(harness.Character.Id);
        harness.SeedParty(harness.Character.Id, Guid.NewGuid());

        _ = await harness.CompleteHandshakeAsync(ct);
        harness.Tick();

        Assert.Equal(harness.Character.NameDisplay, harness.Parties.NameOf(key).ToString());
    }

    private static async Task<(EntityHandle Handle, SessionActor Actor)> DisconnectInCombatAsync(
        OnlineServerHarness harness,
        CancellationToken ct)
    {
        SessionActor actor = await harness.CompleteHandshakeAsync(ct);
        EntityHandle handle = actor.SpawnHandle;
        var tick = harness.Tick();
        using (var write = harness.Zone.World.Write<AttackState>(handle))
        {
            write.Value = write.Value with { FightUntilTick = tick.Tick.Value + 300 };
        }

        Assert.True(actor.TryEnqueue(new SessionMessage.Disconnect(SessionCloseReason.ClientRequest)));
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!actor.HasDisconnected && DateTime.UtcNow < deadline)
        {
            await Task.Delay(5, ct);
        }

        harness.Tick();
        Assert.True(harness.Zone.World.Entities.IsAlive(handle));
        return (handle, actor);
    }
}
