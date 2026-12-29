using CryBits.Client.Combat;
using CryBits.Client.Events;
using CryBits.Client.Inventory;
using CryBits.Client.Progression;
using CryBits.Client.Replication;
using CryBits.Client.Spells;
using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Spells;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Rendering.Animation;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Effects;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Views;

namespace CryBits.Client.World;

/// <summary>
/// The visual effects, hit feel, shake and animation marks the world plays: what starts them, when a
/// marked blow lands, and what a frame draws over the map.
/// </summary>
internal sealed class WorldEffects
{
    private const int PlainHeight = 16;

    private readonly WorldView _view;
    private readonly WorldAnimationCues _animationCues = new();
    internal VisualStage Visuals { get; }
    internal LastingVisuals Lasting { get; }
    internal HitFeel Feel { get; } = new();
    private readonly List<(double Wait, ClientEvent Raised)> _landing = [];

    // The step each character showed last, to see which marked steps it has just reached.
    private readonly Dictionary<EntityKey, (string Clip, ulong Since, int Picture)> _pictures = [];

    public WorldEffects(WorldView view)
    {
        _view = view;
        Visuals = new VisualStage { Gate = view.Atmosphere.Flashes };
        Lasting = new LastingVisuals(view.Content, Visuals);
    }

    /// <summary>The sounds of the marks reached since the last read; the game plays and clears them.</summary>
    public List<MarkSound> MarkSounds { get; } = [];

    /// <summary>Whether effects on others are drawn with fewer particles.</summary>
    public bool LessEffects
    {
        set => Visuals.LessEffects = value;
    }

    /// <summary>Whether the screen may shake.</summary>
    public bool ScreenShake
    {
        set => Visuals.Shakes = value;
    }

    internal void SetReduceFlashing(bool value) => Visuals.ReduceFlashing = Feel.ReduceFlashing = value;

    internal void AdvanceFeel(double seconds) => Feel.Advance(seconds);

    // A stopped character keeps its pose, and its marked steps do not count twice.
    internal void HoldStopped(ulong ticks)
    {
        foreach (var key in Feel.Stopped)
        {
            _animationCues.Hold(key, ticks);
            if (_pictures.TryGetValue(key, out var shown) && shown.Since != 0)
            {
                _pictures[key] = (shown.Clip, shown.Since + ticks, shown.Picture);
            }
        }
    }

    internal void Track(ReplicaEntity entity)
    {
        _animationCues.Observe(entity.Key, entity.Vitals is { MaxHp: > 0, Hp: <= 0 });
        _animationCues.Follow(
            entity.Key,
            entity.Movement is { Moving: true },
            entity.Emote,
            _view.AnimationTick,
            _view.Replica.LastServerTick
        );
    }

    internal void Record(in ClientEvent raised) => _animationCues.Record(raised, _view.AnimationTick);

    internal void ResetFromReplica()
    {
        Visuals.Clear();
        Lasting.Clear();
        Feel.Clear();
        _landing.Clear();
        _pictures.Clear();
    }

    internal void EntityDespawned(EntityKey key) => _pictures.Remove(key);

    internal CharacterAnimationCue? CueFor(IRenderActor entity) =>
        _view.Cutscenes.PuppetCue(entity.Key) ?? _animationCues.CueFor(entity.Key);

    internal WorldPosition Pushed(IRenderActor entity)
    {
        var at = _view.Placement(entity);
        var (x, y) = Feel.Push(entity.Key);
        return x == 0 && y == 0 ? at : new WorldPosition(_view.Snap(at.X + x), _view.Snap(at.Y + y));
    }

    // The attacker starts at once; the number and the flinch wait for the marked step.
    internal bool Delayed(in ClientEvent raised)
    {
        if (HitDelaySeconds(raised) is not (> 0 and var wait))
        {
            return false;
        }

        if (raised is DamageRaised damage)
        {
            _animationCues.Swing(damage, _view.AnimationTick);
        }

        _landing.Add((wait, raised));
        return true;
    }

    internal void Land(double seconds)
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
                _animationCues.Flinch(damage, _view.AnimationTick);
            }

            StartVisual(raised);
            _view.LabelLayer.Show(raised);
        }
    }

    internal void StartVisual(in ClientEvent raised)
    {
        if (raised is SpellRaised spell)
        {
            StartCast(spell);
            return;
        }

        if (raised is not VisualCueRaised cue)
        {
            StartMoments(raised);
            return;
        }

        // Its own player saw the swing on the key press.
        if (
            (cue.Swing && cue.Subject == _view.PlayerKey)
            || !_view.Content.Definitions.VisualEffects.TryGet(cue.Visual, out var effect)
        )
        {
            return;
        }

        // The place and the tick are the same for every player, so two players see the same scatter.
        var seed = VisualStage.SeedFor(cue.At, cue.ServerTick);
        var standing = VisualAnchors.Standing(cue.At, PlainHeight * _view.ArtPixel);
        // Someone who warped may not have been drawn at the new place yet.
        var at = Anchors(cue.Subject) is { } drawn && Near(drawn.Feet, cue.At) ? drawn : standing;
        var source = cue.Target == cue.Subject ? default : cue.Target;
        var sourceAt = Anchors(source);
        Visuals.Start(effect, seed, cue.Subject, at, source, sourceAt);
        FeelHit(effect, cue.Subject, at, source, sourceAt);
    }

    // The effects a game plays by itself when something happens, without being chosen anywhere.
    private void StartMoments(in ClientEvent raised)
    {
        var (moment, on, by) = Moment(raised);
        if (moment == VisualEffectMoment.None)
        {
            return;
        }

        foreach (var effect in _view.Content.Definitions.VisualEffects.Items)
        {
            if (effect.Moment != moment || LastSeen(on) is not { } at)
            {
                continue;
            }

            var source = by == on ? default : by;
            var sourceAt = Anchors(source);
            Visuals.Start(effect, VisualStage.SeedFor(at.Feet, raised.ServerTick), on, at, source, sourceAt);
            // Nothing struck someone who was healed or missed, so they are neither stopped nor pushed.
            var struck = moment is not (VisualEffectMoment.Heal or VisualEffectMoment.Miss);
            FeelHit(effect, on, at, struck ? source : default, sourceAt);
            AddEffectSound(effect, on, at.Feet);
        }
    }

    private static (VisualEffectMoment Moment, EntityKey On, EntityKey By) Moment(in ClientEvent raised) =>
        raised switch
        {
            LevelUpRaised => (VisualEffectMoment.LevelUp, raised.Subject, default),
            EntityDiedRaised => (VisualEffectMoment.Death, raised.Subject, default),
            PickUpRaised => (VisualEffectMoment.PickUp, raised.Subject, default),
            DamageRaised damage => (
                damage.Outcome switch
                {
                    HitOutcome.Heal => VisualEffectMoment.Heal,
                    HitOutcome.Critical => VisualEffectMoment.Critical,
                    HitOutcome.Block => VisualEffectMoment.Block,
                    HitOutcome.Miss or HitOutcome.Dodge => VisualEffectMoment.Miss,
                    _ => VisualEffectMoment.None,
                },
                damage.Target,
                damage.Subject
            ),
            _ => default,
        };

    // Someone who has just left is shown where they were last drawn.
    private VisualAnchors? LastSeen(EntityKey key) =>
        Anchors(key)
        ?? (_view.ShownAt(key) is { } at ? VisualAnchors.Standing(at, PlainHeight * _view.ArtPixel) : null);

    /// <summary>Shows the player's own swing, before the server has heard of it.</summary>
    /// <param name="self">The player.</param>
    /// <param name="visual">The effect of the worn weapon.</param>
    public void ShowSwing(EntityKey self, ContentId<VisualEffectDefinition> visual)
    {
        if (!_view.Content.Definitions.VisualEffects.TryGet(visual, out var effect) || Anchors(self) is not { } at)
        {
            return;
        }

        Visuals.Start(effect, VisualStage.SeedFor(at.Feet, _view.AnimationTick), self, at);
        AddEffectSound(effect, self, at.Feet);
    }

    /// <summary>The seconds from an attacker starting to strike until the blow lands.</summary>
    public double HitDelaySeconds(EntityKey attacker) =>
        _view.Replica.TryGet(attacker, out var entity) && BodyOf(entity) is { SpriteSheet: { } sheet } body
            ? AnimationMarks.HitDelayTicks(body, CharacterAnimationPlayer.DirectionIndex(sheet.Directions, entity))
                / (double)_view.TickRate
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

    /// <summary>Whether the character's walk plays its own step sounds.</summary>
    public bool HasOwnSteps(EntityKey key) =>
        _view.Replica.TryGet(key, out var entity)
        && BodyOf(entity) is { SpriteSheet: { } sheet }
        && sheet.TryGetAnimation(CharacterAnimationNames.Walk, out var walk)
        && walk!.Marks.Any(static mark => mark.Kind == AnimationMarkKind.Sound);

    internal void ObserveMarks(ReplicaEntity entity)
    {
        if (
            BodyOf(entity) is not { } body
            || CharacterAnimationSelector.Playing(entity, body, CueFor(entity), _view.AnimationTick) is not { } playing
            || playing.Clip.Marks.IsEmpty
        )
        {
            _pictures.Remove(entity.Key);
            return;
        }

        var shown = _view.Placement(entity);
        var picture = CharacterAnimationPlayer.Picture(entity, body, playing, shown, _view.ArtPixel);
        // An animation on the clock started when it says; walking and standing are one long run.
        var since = playing.Walking || playing.Clip.Loop ? 0 : _view.AnimationTick - playing.Elapsed;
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
                && _view.Content.Definitions.VisualEffects.TryGet(
                    new ContentId<VisualEffectDefinition>(mark.Reference),
                    out var effect
                )
                && Anchors(entity.Key) is { } at
            )
            {
                Visuals.Start(effect, VisualStage.SeedFor(shown, _view.AnimationTick), entity.Key, at);
                if (effect.Sound is { } sound)
                {
                    MarkSounds.Add(new MarkSound(sound, entity.Key, shown));
                }
            }
        }
    }

    internal void Advance(double seconds)
    {
        Visuals.Advance(seconds, Anchors);
        Lasting.TickRate = _view.TickRate;
        Lasting.Update(_view.Replica.Entities, seconds, Anchors);
        foreach (var begun in Lasting.Begun)
        {
            AddEffectSound(begun.Effect, begun.Owner, begun.At);
        }

        Lasting.Begun.Clear();
    }

    // Only what is drawn moves; clicks are still read with the steady camera.
    internal CameraView Shaken(CameraView camera)
    {
        var (x, y) = Visuals.Shake(_view.ArtPixel);
        return x == 0 && y == 0 ? camera : _view.OverMap(camera, new WorldPosition(x, y));
    }

    internal void AddFlash(DrawListBuilder overlays, CameraView camera)
    {
        if (Visuals.Flash() is { } color)
        {
            var view = camera.VisibleWorld;
            overlays.Add(new DrawQuad(new RectF(view.X, view.Y, view.Width, view.Height), color, SceneLayers.Flash, 1));
        }
    }

    private static bool Near(WorldPosition drawn, WorldPosition told) =>
        Math.Abs(drawn.X - told.X) + Math.Abs(drawn.Y - told.Y) < 3 * WorldUnits.PerTile;

    private void FeelHit(
        VisualEffectDefinition effect,
        EntityKey victim,
        in VisualAnchors at,
        EntityKey attacker,
        VisualAnchors? from
    )
    {
        if (victim == EntityKey.Empty)
        {
            return;
        }

        // Stopping and knocking back take someone who did it; a flash does not.
        if (attacker != EntityKey.Empty && victim != attacker && from is { } source)
        {
            Feel.Strike(effect, victim, at.Feet, attacker, source.Feet, _view.ArtPixel);
        }
        else
        {
            Feel.Flash(effect, victim);
        }
    }

    // What a spell shows on its caster as it goes off.
    private void StartCast(in SpellRaised raised)
    {
        if (
            raised.Kind != SpellEventKind.Cast
            || !_view.Content.Definitions.Spells.TryGet(new ContentId<SpellDefinition>(raised.SpellId), out var spell)
            || spell.CastVisual is not { } visual
            || !_view.Content.Definitions.VisualEffects.TryGet(visual, out var effect)
            || Anchors(raised.Subject) is not { } at
        )
        {
            return;
        }

        Visuals.Start(effect, VisualStage.SeedFor(at.Feet, raised.ServerTick), raised.Subject, at);
        AddEffectSound(effect, raised.Subject, at.Feet);
    }

    // An effect the client starts by itself brings its own sound; a cue's is heard where cues are read.
    private void AddEffectSound(VisualEffectDefinition effect, EntityKey subject, WorldPosition at)
    {
        if (effect.Sound is { } sound)
        {
            MarkSounds.Add(new MarkSound(sound, subject, at, effect.SoundDelayMs / 1000f));
        }
    }

    private VisualAnchors? Anchors(EntityKey key)
    {
        if (key == EntityKey.Empty || !_view.Replica.TryGet(key, out var entity))
        {
            return null;
        }

        var height =
            entity.Appearance.HasSprite && _view.Content.Assets.TryGet(entity.Appearance.Sprite, out var sprite)
                ? sprite.PivotY
                : PlainHeight;
        return VisualAnchors.Standing(_view.Placement(entity), height * _view.ArtPixel) with
        {
            Angle = VisualAnchors.AngleOf(entity.Position.Facing),
        };
    }

    private AssetDescriptor? BodyOf(ReplicaEntity entity) =>
        _view.Content.Assets.TryGet(CharacterLookResolver.BodySheet(entity, _view.Content.Definitions), out var asset)
            ? asset
            : null;
}
