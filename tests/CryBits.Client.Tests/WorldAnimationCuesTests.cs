using CryBits.Client.Events;
using CryBits.Client.World;
using CryBits.Core.Ids;
using CryBits.Rendering.Animation;

namespace CryBits.Client.Tests;

/// <summary>Verifies the client event to character animation cue wiring.</summary>
public sealed class WorldAnimationCuesTests
{
    private static readonly EntityKey Self = new(new Guid("11111111-1111-1111-1111-111111111111"));
    private static readonly EntityKey Spider = new(new Guid("22222222-2222-2222-2222-222222222222"));

    /// <summary>Actual damage, death, despawn, and reset events drive the matching cues.</summary>
    [Fact]
    public void Client_events_have_their_character_cues()
    {
        var cues = new WorldAnimationCues();

        cues.Record(ClientEvent.Damage(1, Self, Spider, 12, critical: false), tick: 10);

        Assert.Equal(new CharacterAnimationCue(CharacterAnimation.Attack, 10), cues.CueFor(Self));
        Assert.Equal(new CharacterAnimationCue(CharacterAnimation.Hurt, 10), cues.CueFor(Spider));

        cues.Record(ClientEvent.EntityDied(2, Spider, Self), tick: 12);

        Assert.Equal(new CharacterAnimationCue(CharacterAnimation.Death, 12), cues.CueFor(Spider));
        Assert.Equal(new CharacterAnimationCue(CharacterAnimation.Attack, 10), cues.CueFor(Self));

        cues.Record(ClientEvent.EntityDespawned(3, Spider), tick: 13);

        Assert.Null(cues.CueFor(Spider));
        Assert.Equal(new CharacterAnimationCue(CharacterAnimation.Attack, 10), cues.CueFor(Self));

        cues.Record(ClientEvent.ReplicaReset(4), tick: 14);

        Assert.Null(cues.CueFor(Self));
    }
}
