using System.Collections.Immutable;
using System.Globalization;

namespace CryBits.Client.Settings;

/// <summary>A window's top-left corner in interface canvas units.</summary>
/// <param name="X">The horizontal position.</param>
/// <param name="Y">The vertical position.</param>
public readonly record struct WindowPosition(float X, float Y);

/// <summary>The identity of one remembered window placement.</summary>
/// <param name="Window">The window element name, such as <c>PartyWindow</c>.</param>
/// <param name="Player">The durable player key, or empty before a character is chosen.</param>
/// <param name="Width">The window width in pixels.</param>
/// <param name="Height">The window height in pixels.</param>
public readonly record struct WindowLayoutKey(string Window, string Player, int Width, int Height);

/// <summary>One remembered placement with its full identity.</summary>
/// <param name="Key">What the placement belongs to.</param>
/// <param name="Position">Where the window's top-left corner sits.</param>
public readonly record struct WindowLayoutEntry(WindowLayoutKey Key, WindowPosition Position);

/// <summary>
/// Immutable remembered window positions, keyed by window, player, and window size.
/// </summary>
/// <remarks>
/// The window name, player key, and pixel size form the key, so one player on a large monitor does
/// not lose the layout they arranged on a small one. The type has no I/O and no Gum types, so layout
/// tests need no window.
/// </remarks>
public sealed class WindowLayout
{
    private readonly ImmutableDictionary<WindowLayoutKey, WindowPosition> _positions;

    private WindowLayout(ImmutableDictionary<WindowLayoutKey, WindowPosition> positions)
    {
        _positions = positions;
    }

    /// <summary>A layout that remembers no positions.</summary>
    public static WindowLayout Empty { get; } = new([]);

    /// <summary>The number of remembered placements.</summary>
    public int Count => _positions.Count;

    /// <summary>Looks up a remembered placement.</summary>
    /// <param name="window">The window element name.</param>
    /// <param name="player">The durable player key, or empty.</param>
    /// <param name="width">The window width in pixels.</param>
    /// <param name="height">The window height in pixels.</param>
    /// <param name="position">The saved position when found.</param>
    /// <returns><see langword="true"/> when the placement was remembered.</returns>
    public bool TryGet(string window, string player, int width, int height, out WindowPosition position)
    {
        ValidateSize(width, height);
        return _positions.TryGetValue(Key(window, player, width, height), out position);
    }

    /// <summary>Returns a new layout with one placement remembered.</summary>
    /// <param name="window">The window element name.</param>
    /// <param name="player">The durable player key, or empty.</param>
    /// <param name="width">The window width in pixels; must be positive.</param>
    /// <param name="height">The window height in pixels; must be positive.</param>
    /// <param name="position">The position to remember; must be finite.</param>
    /// <returns>A new layout; this instance is unchanged.</returns>
    /// <exception cref="ArgumentException"><paramref name="window"/> is empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The size is not positive, or the position is not finite.</exception>
    public WindowLayout With(string window, string player, int width, int height, WindowPosition position)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(window);
        ArgumentNullException.ThrowIfNull(player);
        ValidateSize(width, height);
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(position), position, "A window position must be finite.");
        }

        return new WindowLayout(_positions.SetItem(Key(window, player, width, height), position));
    }

    /// <summary>Returns a new layout without one placement.</summary>
    /// <param name="window">The window element name.</param>
    /// <param name="player">The durable player key, or empty.</param>
    /// <param name="width">The window width in pixels.</param>
    /// <param name="height">The window height in pixels.</param>
    /// <returns>A new layout; this instance is unchanged.</returns>
    public WindowLayout Without(string window, string player, int width, int height)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(window);
        ArgumentNullException.ThrowIfNull(player);
        ValidateSize(width, height);
        return new WindowLayout(_positions.Remove(Key(window, player, width, height)));
    }

    /// <summary>The remembered placements in deterministic key order.</summary>
    /// <returns>The sorted entries.</returns>
    public IReadOnlyList<WindowLayoutEntry> Entries()
    {
        var entries = new List<WindowLayoutEntry>(_positions.Count);
        foreach (var pair in _positions)
        {
            entries.Add(new WindowLayoutEntry(pair.Key, pair.Value));
        }

        entries.Sort(
            static (left, right) =>
            {
                var order = string.CompareOrdinal(left.Key.Window, right.Key.Window);
                if (order != 0)
                {
                    return order;
                }

                order = string.CompareOrdinal(left.Key.Player, right.Key.Player);
                if (order != 0)
                {
                    return order;
                }

                order = left.Key.Width.CompareTo(right.Key.Width);
                return order != 0 ? order : left.Key.Height.CompareTo(right.Key.Height);
            }
        );

        return entries;
    }

    private static WindowLayoutKey Key(string window, string player, int width, int height) =>
        new(window, player ?? string.Empty, width, height);

    private static void ValidateSize(int width, int height)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "A window width must be positive.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "A window height must be positive.");
        }
    }
}

/// <summary>Formats a remembered placement as <c>window|player|widthxheight|x,y</c>.</summary>
public static class WindowLayoutText
{
    /// <summary>Formats one placement for the user options file.</summary>
    /// <param name="entry">The entry to format.</param>
    /// <returns>The single line, without a line break.</returns>
    public static string Format(in WindowLayoutEntry entry) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{entry.Key.Window}|{entry.Key.Player}|{entry.Key.Width}x{entry.Key.Height}|{entry.Position.X:R},{entry.Position.Y:R}"
        );

    /// <summary>Attempts to parse one placement line.</summary>
    /// <param name="line">The text to parse.</param>
    /// <param name="entry">The parsed entry when valid.</param>
    /// <returns><see langword="true"/> when the line is a valid placement.</returns>
    public static bool TryParse(string? line, out WindowLayoutEntry entry)
    {
        entry = default;
        if (line is null)
        {
            return false;
        }

        var parts = line.Split('|');
        if (parts.Length != 4 || parts[0].Length == 0)
        {
            return false;
        }

        var size = parts[2].Split('x');
        if (
            size.Length != 2
            || !int.TryParse(size[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var width)
            || !int.TryParse(size[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var height)
            || width <= 0
            || height <= 0
        )
        {
            return false;
        }

        var position = parts[3].Split(',');
        if (
            position.Length != 2
            || !float.TryParse(position[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            || !float.TryParse(position[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            || !float.IsFinite(x)
            || !float.IsFinite(y)
        )
        {
            return false;
        }

        entry = new WindowLayoutEntry(new WindowLayoutKey(parts[0], parts[1], width, height), new WindowPosition(x, y));
        return true;
    }
}
