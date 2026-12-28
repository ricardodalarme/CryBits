namespace CryBits.Client.Maps;

/// <summary>Keeps the names on the large map from being written over each other.</summary>
public static class MapLabels
{
    /// <summary>
    /// Where one name goes: at the wished spot, or else the nearest line below or above it that is free.
    /// The place is remembered, so the names that follow keep clear of it.
    /// </summary>
    /// <param name="taken">The names already written: left, top, width and height.</param>
    /// <param name="x">The wished left edge.</param>
    /// <param name="y">The wished top edge.</param>
    /// <param name="width">The width of the name.</param>
    /// <param name="height">The height of the name.</param>
    /// <param name="pictureHeight">The height of the map picture, which no name leaves.</param>
    public static float Place(
        ICollection<(float X, float Y, float Width, float Height)> taken,
        float x,
        float y,
        float width,
        float height,
        float pictureHeight
    )
    {
        ArgumentNullException.ThrowIfNull(taken);
        var lowest = Math.Max(0, pictureHeight - height);
        var chosen = Math.Clamp(y, 0, lowest);
        var rows = height > 0 ? (int)(pictureHeight / height) : 0;
        for (var step = 0; step <= 2 * rows; step++)
        {
            // 0, one down, one up, two down, two up, and so on.
            var candidate = y + ((step % 2 == 1 ? (step + 1) / 2 : -(step / 2)) * height);
            if (candidate >= 0 && candidate <= lowest && !Overlaps(taken, x, candidate, width, height))
            {
                chosen = candidate;
                break;
            }
        }

        taken.Add((x, chosen, width, height));
        return chosen;
    }

    private static bool Overlaps(
        ICollection<(float X, float Y, float Width, float Height)> taken,
        float x,
        float y,
        float width,
        float height
    )
    {
        foreach (var other in taken)
        {
            if (x < other.X + other.Width && other.X < x + width && y < other.Y + other.Height && other.Y < y + height)
            {
                return true;
            }
        }

        return false;
    }
}
