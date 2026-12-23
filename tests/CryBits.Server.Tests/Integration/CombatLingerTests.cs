using CryBits.Contracts.Components;
using CryBits.Core.Ids;
using CryBits.Server.Sessions;
using CombatComponent = CryBits.Contracts.Components.Combat;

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
        Assert.True(harness.Zone.World.Has<CombatComponent>(handle));
        var beforeTick = harness.Tick();
        using (var write = harness.Zone.World.Write<CombatComponent>(handle))
        {
            write.Value = write.Value with { FightUntilTick = beforeTick.Tick.Value + 300 };
        }

        // Disconnect the session while in combat.
        actor.RequestAbort(SessionCloseReason.ClientRequest);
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
        using (var write = harness.Zone.World.Write<CombatComponent>(originalHandle))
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
}
