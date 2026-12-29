using CryBits.Client.Events;
using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Animation;
using CryBits.Rendering.Effects;
using CryBits.Rendering.Views;

namespace CryBits.Client.World;

/// <summary>A sound a mark asks for.</summary>
/// <param name="Sound">The sound, or empty for the step sound of the map.</param>
/// <param name="Subject">Who makes it.</param>
/// <param name="At">Where.</param>
/// <param name="Wait">The seconds until it is due.</param>
internal readonly record struct MarkSound(AssetId Sound, EntityKey Subject, WorldPosition At, float Wait = 0);

// What a maker marked on the steps of an animation: sounds, effects and when the blow lands.
internal sealed partial class WorldView
{
    // The step each character showed last, to see which marked steps it has just reached.
    private readonly Dictionary<EntityKey, (string Clip, ulong Since, int Picture)> _pictures = [];
    private readonly List<(double Wait, ClientEvent Raised)> _landing = [];

    /// <summary>The sounds of the marks reached since the last read; the game plays and clears them.</summary>
    public List<MarkSound> MarkSounds { get; } = [];

    /// <summary>Whether the character's walk plays its own step sounds.</summary>
    public bool HasOwnSteps(EntityKey key) =>
        _replica.TryGet(key, out var entity)
        && BodyOf(entity) is { SpriteSheet: { } sheet }
        && sheet.TryGetAnimation(CharacterAnimationNames.Walk, out var walk)
        && walk!.Marks.Any(static mark => mark.Kind == AnimationMarkKind.Sound);

    /// <summary>The seconds from an attacker starting to strike until the blow lands.</summary>
    public double HitDelaySeconds(EntityKey attacker) =>
        _replica.TryGet(attacker, out var entity) && BodyOf(entity) is { SpriteSheet: { } sheet } body
            ? AnimationMarks.HitDelayTicks(body, CharacterAnimationPlayer.DirectionIndex(sheet.Directions, entity))
                / (double)TickRate
            : 0;

    /// <summary>The seconds a damage or what it shows waits: only a blow that reaches its target has a marked step.</summary>
    public double HitDelaySeconds(in ClientEvent raised) =>
        raised switch
        {
            DamageRaised { Source: DamageSource.Swing } damage when damage.Outcome != HitOutcome.Heal =>
                HitDelaySeconds(damage.Subject),
            VisualCueRaised { OnBlow: true } cue => HitDelaySeconds(cue.Target),
            _ => 0,
        };

    private AssetDescriptor? BodyOf(ReplicaEntity entity) =>
        _content.Assets.TryGet(CharacterLookResolver.BodySheet(entity, _content.Definitions), out var asset)
            ? asset
            : null;

    private void ObserveMarks(ReplicaEntity entity)
    {
        if (
            BodyOf(entity) is not { } body
            || CharacterAnimationSelector.Playing(entity, body, CueFor(entity), _animationTick) is not { } playing
            || playing.Clip.Marks.IsEmpty
        )
        {
            _pictures.Remove(entity.Key);
            return;
        }

        var shown = Placement(entity);
        var picture = CharacterAnimationPlayer.Picture(entity, body, playing, shown, ArtPixel);
        // An animation on the clock started when it says; walking and standing are one long run.
        var since = playing.Walking || playing.Clip.Loop ? 0 : _animationTick - playing.Elapsed;
        var before =
            _pictures.TryGetValue(entity.Key, out var last) && last.Clip == playing.Clip.Name && last.Since == since
                ? last.Picture
                : -1;
        _pictures[entity.Key] = (playing.Clip.Name, since, picture);
        if (before == picture)
        {
            return;
        }

        foreach (var mark in playing.Clip.Marks)
        {
            if (!AnimationMarks.Reached(mark.Step, before, picture))
            {
                continue;
            }

            if (mark.Kind == AnimationMarkKind.Sound)
            {
                MarkSounds.Add(new MarkSound(new AssetId(mark.Reference), entity.Key, shown));
            }
            else if (
                mark.Kind == AnimationMarkKind.Effect
                && _content.Definitions.VisualEffects.TryGet(
                    new ContentId<VisualEffectDefinition>(mark.Reference),
                    out var effect
                )
                && Anchors(entity.Key) is { } at
            )
            {
                _visuals.Start(effect, VisualStage.SeedFor(shown, _animationTick), entity.Key, at);
                if (effect.Sound is { } sound)
                {
                    MarkSounds.Add(new MarkSound(sound, entity.Key, shown));
                }
            }
        }
    }

    // A stopped character keeps its pose, and its marked steps do not count twice.
    private void HoldStopped(ulong ticks)
    {
        foreach (var key in _feel.Stopped)
        {
            _animationCues.Hold(key, ticks);
            if (_pictures.TryGetValue(key, out var shown) && shown.Since != 0)
            {
                _pictures[key] = (shown.Clip, shown.Since + ticks, shown.Picture);
            }
        }
    }

    // The attacker starts at once; the number and the flinch wait for the marked step.
    private bool Delayed(in ClientEvent raised)
    {
        if (HitDelaySeconds(raised) is not (> 0 and var wait))
        {
            return false;
        }

        if (raised is DamageRaised damage)
        {
            _animationCues.Swing(damage, _animationTick);
        }

        _landing.Add((wait, raised));
        return true;
    }

    private void Land(double seconds, EntityKey player)
    {
        for (var index = 0; index < _landing.Count; index++)
        {
            var (wait, raised) = _landing[index];
            if (wait > seconds)
            {
                _landing[index] = (wait - seconds, raised);
                continue;
            }

            _landing.RemoveAt(index--);
            if (raised is DamageRaised damage)
            {
                _animationCues.Flinch(damage, _animationTick);
            }

            StartVisual(raised);
            Feedback.Show(_labels, raised, player, Words, HideSmallNumbers && IsSmallHit(raised));
        }
    }
}
