using CryBits.Client.Events;
using CryBits.Core.Ids;
using CryBits.Core.Math;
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
        var seed = (uint)HashCode.Combine(raised.At.X, raised.At.Y, raised.ServerTick);
        var at = Anchors(raised.Subject) ?? VisualAnchors.Standing(raised.At, PlainHeight * ArtPixel);
        _visuals.Start(effect, seed, raised.Subject, at);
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
        return VisualAnchors.Standing(Placement(entity), height * ArtPixel);
    }
}
