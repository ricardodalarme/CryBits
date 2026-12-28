using CryBits.Content.Definitions;
using CryBits.Contracts.Modules.Wire;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Core.Time;
using CryBits.Gameplay.Server.Effects;
using CryBits.Gameplay.Server.Registration;
using CryBits.Gameplay.Shared.Effects;
using CryBits.Networking.Messages;
using CryBits.Server.Replication.Events;
using CryBits.Simulation.Buffers;

namespace CryBits.Server.Tests.Replication;

/// <summary>Which visual cues of a tick one player is sent, and what they name.</summary>
public sealed class VisualCueDeliveryTests
{
    private static readonly ContentId<VisualEffectDefinition> Visual = new(
        Guid.Parse("e27f0000-0000-4000-8000-000000000001")
    );

    [Fact]
    public void A_cue_reaches_only_an_observer_that_sees_where_it_happens()
    {
        var harness = new ReplicationHarness();
        var npc = ReplicationTestKit.NewNpc(harness.Zone, 11, 10);
        harness.Sync();
        var map = harness.Observer.Position.Map;
        var near = new TilePosition(11, 10).ToWorldCenter();
        var far = new TilePosition(2000, 2000).ToWorldCenter();

        var sent = Deliver(
            harness,
            new VisualCueEvent(npc, Visual, map, near, new Tick(3)),
            new VisualCueEvent(EntityHandle.None, Visual, map, near, new Tick(3)),
            new VisualCueEvent(EntityHandle.None, Visual, map, far, new Tick(3))
        );

        Assert.Equal(2, sent.Count);
        Assert.Equal(harness.AliasOf(npc).Value, sent[0].Entity.Index);
        Assert.True(sent[1].Entity.IsNone);
    }

    [Fact]
    public void Something_the_observer_cannot_see_is_not_named()
    {
        var harness = new ReplicationHarness();
        var far = ReplicationTestKit.NewNpc(harness.Zone, 200, 200);
        harness.Sync();

        var sent = Deliver(
            harness,
            new VisualCueEvent(
                far,
                Visual,
                harness.Observer.Position.Map,
                new TilePosition(11, 10).ToWorldCenter(),
                new Tick(3),
                far
            )
        );

        var cue = Assert.Single(sent);
        Assert.True(cue.Entity.IsNone);
        Assert.True(cue.Source.IsNone);
    }

    [Fact]
    public void A_player_is_sent_at_most_the_cap_of_cues_in_a_tick()
    {
        var harness = new ReplicationHarness();
        harness.Sync();
        var cue = new VisualCueEvent(
            EntityHandle.None,
            Visual,
            harness.Observer.Position.Map,
            new TilePosition(11, 10).ToWorldCenter(),
            new Tick(3)
        );

        var sent = Deliver(harness, [.. Enumerable.Repeat(cue, EffectsServer.MaxCuesPerTick + 8)]);

        Assert.Equal(32, EffectsServer.MaxCuesPerTick);
        Assert.Equal(EffectsServer.MaxCuesPerTick, sent.Count);
    }

    private static List<VisualCueEvent> Deliver(ReplicationHarness harness, params VisualCueEvent[] facts)
    {
        var dispatcher = new ModuleEventDispatcher(RpgServer.CreateDefaultGame());
        var accumulator = new TickEventAccumulator();
        dispatcher.RegisterCaptures(accumulator);
        var events = new EventBuffer();
        events.BeginPhase();
        foreach (var fact in facts)
        {
            events.Emit(in fact);
        }

        events.EndPhase();
        accumulator.Capture(events);

        var frames = new List<ModuleEvent>();
        dispatcher.Dispatch(harness.Observer, harness.LocalPlayer, accumulator, 3, frames.Add);
        return
        [
            .. frames.Select(static frame =>
            {
                Assert.True(WireContract.TryRead(frame.Payload.Span, out VisualCueEvent cue));
                return cue;
            }),
        ];
    }
}
