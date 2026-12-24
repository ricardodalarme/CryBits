using CryBits.Client.Game;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Views;

namespace CryBits.Client.World;

/// <summary>Picks the character under a click and marks the ground under the target.</summary>
internal sealed partial class WorldView
{
    private const int MarkHalf = 560;
    private const int MarkArm = 320;
    private const int MarkWidth = 96;

    /// <summary>The target and whether it is friendly, or an empty key for none.</summary>
    public Func<(EntityKey Key, bool Friendly)> Target { get; set; } = static () => (EntityKey.Empty, false);

    /// <summary>The NPC or player drawn under a window pixel, the frontmost first.</summary>
    public EntityKey At(int x, int y, int width, int height)
    {
        var scale = Display.WorldScale(width, height, _content.Rules.TileSize);
        CameraView camera = Camera(_player, width, height, scale);
        var worldX = camera.OriginX + (int)((long)x * camera.ZoomDenominator / camera.ZoomNumerator);
        var worldY = camera.OriginY + (int)((long)y * camera.ZoomDenominator / camera.ZoomNumerator);
        var found = EntityKey.Empty;
        var front = int.MinValue;
        foreach (ReplicaEntity entity in _replica.Entities)
        {
            WorldPosition at = Placement(entity);
            if (entity.Key != _player
                && Math.Abs(at.X - worldX) <= WorldUnits.PerTile / 2
                && Math.Abs(at.Y - worldY) <= WorldUnits.PerTile * 3 / 4
                && at.Y > front)
            {
                (found, front) = (entity.Key, at.Y);
            }
        }

        return found;
    }

    // Shape tells the two apart as well as colour: corners around a monster, two bars beside a friend.
    private void AddTargetMark(DrawListBuilder overlays)
    {
        var (key, friendly) = Target();
        if (key.IsEmpty || !_replica.TryGet(key, out ReplicaEntity? entity))
        {
            return;
        }

        WorldPosition at = Placement(entity);
        var color = friendly ? new Rgba(90, 230, 120, 255) : new Rgba(240, 70, 60, 255);
        void Bar(int x, int y, int width, int height) => overlays.Add(new DrawQuad(
            new RectF(x, y, width, height), color, SceneLayers.GroundEntities, at.Y - 1));

        foreach (var side in (ReadOnlySpan<int>)[-1, 1])
        {
            var x = side < 0 ? at.X - MarkHalf : at.X + MarkHalf - MarkWidth;
            if (friendly)
            {
                Bar(x, at.Y - MarkHalf, MarkWidth, 2 * MarkHalf);
                continue;
            }

            foreach (var end in (ReadOnlySpan<int>)[-1, 1])
            {
                var y = end < 0 ? at.Y - MarkHalf : at.Y + MarkHalf - MarkWidth;
                Bar(side < 0 ? x : x + MarkWidth - MarkArm, y, MarkArm, MarkWidth);
                Bar(x, end < 0 ? y : y + MarkWidth - MarkArm, MarkWidth, MarkArm);
            }
        }
    }
}
