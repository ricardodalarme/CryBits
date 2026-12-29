using CryBits.Client.Combat;
using CryBits.Client.Events;
using CryBits.Client.Spells;
using CryBits.Client.Startup;
using CryBits.Client.World;
using CryBits.Content.Definitions.Combat;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Rendering.Animation;
using CryBits.Rendering.Views;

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

        cues.Record(DamageRaised.Create(1, Self, Spider, 12, critical: false), tick: 10);

        Assert.Equal(new CharacterAnimationCue(CharacterAnimation.Attack, 10), cues.CueFor(Self));
        Assert.Equal(new CharacterAnimationCue(CharacterAnimation.Hurt, 10), cues.CueFor(Spider));

        cues.Record(EntityDiedRaised.Create(2, Spider, Self), tick: 12);

        Assert.Equal(new CharacterAnimationCue(CharacterAnimation.Death, 12), cues.CueFor(Spider));
        Assert.Equal(new CharacterAnimationCue(CharacterAnimation.Attack, 10), cues.CueFor(Self));

        cues.Record(EntityDespawnedRaised.Create(3, Spider), tick: 13);

        Assert.Null(cues.CueFor(Spider));
        Assert.Equal(new CharacterAnimationCue(CharacterAnimation.Attack, 10), cues.CueFor(Self));

        cues.Record(ReplicaResetRaised.Create(4), tick: 14);

        Assert.Null(cues.CueFor(Self));
    }

    [Fact]
    public void A_swing_at_nobody_shows_the_attack_and_is_heard_by_those_watching()
    {
        var cues = new WorldAnimationCues();

        cues.Record(SwungRaised.Create(1, Spider), tick: 10);

        Assert.Equal(new CharacterAnimationCue(CharacterAnimation.Attack, 10), cues.CueFor(Spider));
        var sounds = BuiltInWindows.Alone();
        Assert.Equal("swing", sounds.Cue(SwungRaised.Create(1, Spider), Self));
        // Its own player heard it on the key press.
        Assert.Null(sounds.Cue(SwungRaised.Create(1, Self), Self));
    }

    /// <summary>A cast spell and an animation started by name reach the character.</summary>
    [Fact]
    public void Casting_and_own_animations_have_cues()
    {
        var cues = new WorldAnimationCues();

        cues.Follow(Self, moving: false, new EmoteView("sit", 40), tick: 7);
        cues.Follow(Self, moving: false, new EmoteView("sit", 40), tick: 9);

        Assert.Equal("sit", cues.CueFor(Self)!.Value.Emote);
        Assert.Equal(7UL, cues.CueFor(Self)!.Value.EmoteStartTick);

        cues.Follow(Self, moving: false, new EmoteView("sit", 41), tick: 12);

        Assert.Equal(12UL, cues.CueFor(Self)!.Value.EmoteStartTick);

        cues.Follow(Self, moving: false, new EmoteView(string.Empty, 0), tick: 13);

        Assert.Null(cues.CueFor(Self));
    }

    /// <summary>A spell's own damage keeps the cast pose; a weapon's still shows the attack.</summary>
    [Fact]
    public void Spell_damage_does_not_replace_the_cast_pose()
    {
        var cues = new WorldAnimationCues();

        cues.Record(SpellRaised.Create(1, Self, Spider, Guid.NewGuid(), SpellEventKind.Cast), tick: 10);
        cues.Record(DamageRaised.Create(1, Self, Spider, 18, critical: false, source: DamageSource.Effect), tick: 11);

        Assert.Equal(new CharacterAnimationCue(CharacterAnimation.Cast, 10), cues.CueFor(Self));
        Assert.Equal(CharacterAnimation.Hurt, cues.CueFor(Spider)!.Value.Animation);

        cues.Record(DamageRaised.Create(2, Self, Spider, 3, critical: false), tick: 12);

        Assert.Equal(CharacterAnimation.Attack, cues.CueFor(Self)!.Value.Animation);
    }

    /// <summary>A hit does not restart the attack animation that the wind-up started.</summary>
    [Fact]
    public void A_hit_keeps_the_attack_cue_started_by_the_wind_up()
    {
        var cues = new WorldAnimationCues();

        cues.Record(SwungRaised.Create(1, Self), tick: 10);
        cues.Record(DamageRaised.Create(2, Self, Spider, 12, critical: false), tick: 13);

        Assert.Equal(new CharacterAnimationCue(CharacterAnimation.Attack, 10), cues.CueFor(Self));
        Assert.Equal(new CharacterAnimationCue(CharacterAnimation.Hurt, 13), cues.CueFor(Spider));
    }

    /// <summary>A character who comes into view shows an old animation where it is by now.</summary>
    [Fact]
    public void An_old_own_animation_is_not_started_over()
    {
        var cues = new WorldAnimationCues();

        cues.Follow(Self, moving: false, new EmoteView("wave", 40), tick: 500, serverTick: 340);

        Assert.Equal(200UL, cues.CueFor(Self)!.Value.EmoteStartTick);
    }

    /// <summary>Being hit remembers the swing it interrupted, through more than one hit.</summary>
    [Fact]
    public void A_hit_keeps_when_the_interrupted_attack_started()
    {
        var cues = new WorldAnimationCues();

        cues.Record(DamageRaised.Create(1, Self, Spider, 12, critical: false), tick: 10);
        cues.Record(DamageRaised.Create(2, Spider, Self, 3, critical: false), tick: 11);
        cues.Record(DamageRaised.Create(3, Spider, Self, 3, critical: false), tick: 12);

        Assert.Equal(new CharacterAnimationCue(CharacterAnimation.Hurt, 12, 10), cues.CueFor(Self));
    }

    /// <summary>A respawn stops a death clip that is still running, but an early death event is kept.</summary>
    [Fact]
    public void A_death_cue_ends_when_the_entity_comes_back_to_life()
    {
        var cues = new WorldAnimationCues();
        cues.Record(EntityDiedRaised.Create(1, Self, Spider), tick: 10);

        cues.Observe(Self, dead: false);
        Assert.NotNull(cues.CueFor(Self));

        cues.Observe(Self, dead: true);
        Assert.NotNull(cues.CueFor(Self));

        cues.Observe(Self, dead: false);
        Assert.Null(cues.CueFor(Self));
    }
}
