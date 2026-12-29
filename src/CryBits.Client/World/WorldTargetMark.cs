using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;

namespace CryBits.Client.World;

/// <summary>The corners or bars drawn around the target the player aims at.</summary>
internal sealed class WorldTargetMark(WorldView view)
{
    private const int MarkHalf = 560;
    private const int MarkArm = 320;
    private const int MarkWidth = 96;

    /// <summary>The target and whether it is friendly, or an empty key for none.</summary>
    public Func<(EntityKey Key, bool Friendly)> Target { get; set; } = static () => (EntityKey.Empty, false);

    // Shape tells the two apart as well as colour: corners around a monster, two bars beside a friend.
    public void Add(DrawListBuilder overlays)
    {
        var (key, friendly) = Target();
        if (key.IsEmpty || !view.Replica.TryGet(key, out var entity))
        {
            return;
        }

        var at = view.Placement(entity);
        var color = friendly ? new Rgba(90, 230, 120, 255) : new Rgba(240, 70, 60, 255);
        void Bar(int x, int y, int width, int height) =>
            overlays.Add(new DrawQuad(new RectF(x, y, width, height), color, SceneLayers.GroundEntities, at.Y - 1));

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
