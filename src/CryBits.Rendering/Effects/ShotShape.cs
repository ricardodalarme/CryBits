using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Effects;

/// <summary>How a shot in flight is drawn, shared by the game and the editor's previews.</summary>
public static class ShotShape
{
    private const int Size = 512;
    private const int ShaftWidth = 96;

    /// <summary>Appends one shot.</summary>
    /// <param name="into">The list being built.</param>
    /// <param name="sprite">Its picture, or empty for a plain square.</param>
    /// <param name="x">Where it is, across, in world units.</param>
    /// <param name="y">Where it is, down, in world units.</param>
    /// <param name="layer">The layer it is drawn on.</param>
    /// <param name="flight">The way an arrow without a picture flies, drawn as a thin shaft.</param>
    public static void Add(DrawListBuilder into, AssetId sprite, int x, int y, int layer, (int X, int Y)? flight = null)
    {
        ArgumentNullException.ThrowIfNull(into);
        var area = new RectF(x - (Size / 2), y - (Size / 2), Size, Size);
        if (!sprite.IsEmpty)
        {
            into.Add(new DrawSprite(sprite, area, null, layer, y, Rgba.White, SpriteFlip.None));
        }
        else if (flight is { } way)
        {
            var across = Math.Abs(way.X) >= Math.Abs(way.Y);
            var (width, height) = across ? (Size, ShaftWidth) : (ShaftWidth, Size);
            var shaft = new RectF(x - (width / 2), y - (height / 2), width, height);
            into.Add(new DrawQuad(shaft, new Rgba(235, 220, 180, 255), layer, y));
        }
        else
        {
            into.Add(new DrawQuad(area, new Rgba(255, 200, 80, 255), layer, y));
        }
    }
}
