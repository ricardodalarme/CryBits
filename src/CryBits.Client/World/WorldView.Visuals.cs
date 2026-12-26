using CryBits.Contracts.Spells;
using CryBits.Client.Events;
using CryBits.Content.Definitions;
using CryBits.Contracts.Events;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Effects;
using CryBits.Rendering.Views;

namespace CryBits.Client.World;

// The visual effects on the map.
internal sealed partial class WorldView
{
    // A character without a picture is taken to be this many art pixels tall.
    private const int PlainHeight = 16;

    private void StartVisual(in ClientEvent raised)
    {
        if (raised.Kind == ClientEventKind.Spell)
        {
            StartCast(raised);
            return;
        }

        if (raised.Kind != ClientEventKind.VisualCue)
        {
            StartMoments(raised);
            return;
        }

        // Its own player saw the swing on the key press.
        if ((raised.Swing && raised.Subject == _player)
            || !_content.Definitions.VisualEffects.TryGet(raised.Visual, out var effect))
        {
            return;
        }

        // The place and the tick are the same for every player, so two players see the same scatter.
        var seed = VisualStage.SeedFor(raised.At, raised.ServerTick);
        var standing = VisualAnchors.Standing(raised.At, PlainHeight * ArtPixel);
        // Someone who warped may not have been drawn at the new place yet.
        var at = Anchors(raised.Subject) is { } drawn && Near(drawn.Feet, raised.At) ? drawn : standing;
        var source = raised.Target == raised.Subject ? default : raised.Target;
        var sourceAt = Anchors(source);
        _visuals.Start(effect, seed, raised.Subject, at, source, sourceAt);
        Feel(effect, raised.Subject, at, source, sourceAt);
    }

    private static bool Near(WorldPosition drawn, WorldPosition told) =>
        Math.Abs(drawn.X - told.X) + Math.Abs(drawn.Y - told.Y) < 3 * WorldUnits.PerTile;

    private void Feel(
        VisualEffectDefinition effect, EntityKey victim, in VisualAnchors at, EntityKey attacker, VisualAnchors? from)
    {
        if (victim == EntityKey.Empty)
        {
            return;
        }

        // Stopping and knocking back take someone who did it; a flash does not.
        if (attacker != EntityKey.Empty && victim != attacker && from is { } source)
        {
            _feel.Strike(effect, victim, at.Feet, attacker, source.Feet, ArtPixel);
        }
        else
        {
            _feel.Flash(effect, victim);
        }
    }

    // The effects a game plays by itself when something happens, without being chosen anywhere.
    private void StartMoments(in ClientEvent raised)
    {
        var (moment, on, by) = Moment(raised);
        if (moment == VisualEffectMoment.None)
        {
            return;
        }

        foreach (var effect in _content.Definitions.VisualEffects.Items)
        {
            if (effect.Moment != moment || LastSeen(on) is not { } at)
            {
                continue;
            }

            var source = by == on ? default : by;
            var sourceAt = Anchors(source);
            _visuals.Start(effect, VisualStage.SeedFor(at.Feet, raised.ServerTick), on, at, source, sourceAt);
            // Nothing struck someone who was healed or missed, so they are neither stopped nor pushed.
            var struck = moment is not (VisualEffectMoment.Heal or VisualEffectMoment.Miss);
            Feel(effect, on, at, struck ? source : default, sourceAt);
            AddEffectSound(effect, on, at.Feet);
        }
    }

    private static (VisualEffectMoment Moment, EntityKey On, EntityKey By) Moment(in ClientEvent raised) =>
        raised.Kind switch
        {
            ClientEventKind.LevelUp => (VisualEffectMoment.LevelUp, raised.Subject, default),
            ClientEventKind.EntityDied => (VisualEffectMoment.Death, raised.Subject, default),
            ClientEventKind.PickUp => (VisualEffectMoment.PickUp, raised.Subject, default),
            ClientEventKind.Damage => ((HitOutcome)raised.Detail switch
            {
                HitOutcome.Heal => VisualEffectMoment.Heal,
                HitOutcome.Critical => VisualEffectMoment.Critical,
                HitOutcome.Block => VisualEffectMoment.Block,
                HitOutcome.Miss or HitOutcome.Dodge => VisualEffectMoment.Miss,
                _ => VisualEffectMoment.None,
            }, raised.Target, raised.Subject),
            _ => default,
        };

    // Someone who has just left is shown where they were last drawn.
    private VisualAnchors? LastSeen(EntityKey key) =>
        Anchors(key)
        ?? (_shown.TryGetValue(key, out var at) ? VisualAnchors.Standing(at, PlainHeight * ArtPixel) : null);

    /// <summary>Shows the player's own swing, before the server has heard of it.</summary>
    /// <param name="self">The player.</param>
    /// <param name="visual">The effect of the worn weapon.</param>
    public void ShowSwing(EntityKey self, ContentId<VisualEffectDefinition> visual)
    {
        if (!_content.Definitions.VisualEffects.TryGet(visual, out var effect) || Anchors(self) is not { } at)
        {
            return;
        }

        _visuals.Start(effect, VisualStage.SeedFor(at.Feet, _animationTick), self, at);
        AddEffectSound(effect, self, at.Feet);
    }

    // Where a character is drawn, with the knock of a hit.
    private WorldPosition Pushed(ReplicaEntity entity)
    {
        var at = Placement(entity);
        var (x, y) = _feel.Push(entity.Key);
        return x == 0 && y == 0 ? at : new WorldPosition(Snap(at.X + x), Snap(at.Y + y));
    }

    // What a spell shows on its caster as it goes off.
    private void StartCast(in ClientEvent raised)
    {
        if ((SpellEventKind)raised.Detail != SpellEventKind.Cast
            || !Guid.TryParse(raised.Message, out var id)
            || !_content.Definitions.Spells.TryGet(new ContentId<SpellDefinition>(id), out var spell)
            || spell.CastVisual is not { } visual
            || !_content.Definitions.VisualEffects.TryGet(visual, out var effect)
            || Anchors(raised.Subject) is not { } at)
        {
            return;
        }

        _visuals.Start(effect, VisualStage.SeedFor(at.Feet, raised.ServerTick), raised.Subject, at);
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

    /// <summary>Whether effects on others are drawn with fewer particles.</summary>
    public bool LessEffects
    {
        set => _visuals.LessEffects = value;
    }

    /// <summary>Whether the screen may shake.</summary>
    public bool ScreenShake
    {
        set => _visuals.Shakes = value;
    }

    // Only what is drawn moves; clicks are still read with the steady camera.
    private CameraView Shaken(CameraView camera)
    {
        var (x, y) = _visuals.Shake(ArtPixel);
        return x == 0 && y == 0
            ? camera
            : new CameraView(
                camera.OriginX + x, camera.OriginY + y, camera.ZoomNumerator, camera.ZoomDenominator,
                camera.ViewportWidth, camera.ViewportHeight);
    }

    private void AddEffectFlash(DrawListBuilder overlays, CameraView camera)
    {
        if (_visuals.Flash() is { } color)
        {
            var view = camera.VisibleWorld;
            overlays.Add(new DrawQuad(new RectF(view.X, view.Y, view.Width, view.Height), color, SceneLayers.Flash, 1));
        }
    }

    private int ArtPixel => Math.Max(1, WorldUnits.PerTile / _content.Rules.TileSize);

    private VisualAnchors? Anchors(EntityKey key)
    {
        if (key == EntityKey.Empty || !_replica.TryGet(key, out ReplicaEntity? entity))
        {
            return null;
        }

        var height = entity.Appearance.HasSprite && _content.Assets.TryGet(entity.Appearance.Sprite, out var sprite)
            ? sprite.PivotY
            : PlainHeight;
        return VisualAnchors.Standing(Placement(entity), height * ArtPixel) with
        {
            Angle = VisualAnchors.AngleOf(entity.Position.Facing),
        };
    }
}
