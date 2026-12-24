using CryBits.Client.Events;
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
