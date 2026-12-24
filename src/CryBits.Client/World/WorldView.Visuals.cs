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

        if (raised.Kind != ClientEventKind.VisualCue
            || !_content.Definitions.VisualEffects.TryGet(raised.Visual, out var effect))
        {
            return;
        }

        // The place and the tick are the same for every player, so two players see the same scatter.
        var seed = VisualStage.SeedFor(raised.At, raised.ServerTick);
        var at = Anchors(raised.Subject) ?? VisualAnchors.Standing(raised.At, PlainHeight * ArtPixel);
        var source = raised.Target == raised.Subject ? default : raised.Target;
        _visuals.Start(effect, seed, raised.Subject, at, source, Anchors(source));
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
