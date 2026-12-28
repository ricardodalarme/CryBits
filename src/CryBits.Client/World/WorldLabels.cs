using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Scenes;

namespace CryBits.Client.World;

/// <summary>One character or item that may carry a name and a health bar.</summary>
/// <param name="Key">Who it is.</param>
/// <param name="X">The horizontal centre, in interface units.</param>
/// <param name="Top">The top of its picture, in interface units.</param>
/// <param name="Name">The name plate, or empty.</param>
/// <param name="Color">The name color.</param>
/// <param name="Health">Health from 0 to 1, or <see langword="null"/> for no bar.</param>
/// <param name="Title">A second, quieter line under the name, or empty.</param>
/// <param name="Mark">A quest mark above the name, or empty.</param>
public readonly record struct LabelSubject(
    EntityKey Key,
    int X,
    int Top,
    string Name,
    Rgba Color,
    double? Health,
    string Title = "",
    string Mark = ""
);

/// <summary>
/// Name plates, health bars and the numbers that float up from hits. It only turns facts into draw
/// commands, so it is tested without a window.
/// </summary>
public sealed class WorldLabels
{
    private const double FloatSeconds = 1.1;
    private const int BarWidth = 30;
    private const int NameRoom = 80;
    private const int Rise = 28;

    private readonly AssetId _font;
    private readonly int _lineHeight;
    private readonly List<(EntityKey Over, string Text, Rgba Color, double Born, int Column)> _floating = [];
    private readonly Dictionary<EntityKey, (int X, int Top)> _places = [];
    private double _now;

    /// <summary>Creates the labels.</summary>
    /// <param name="font">The font asset the text is drawn with.</param>
    /// <param name="lineHeight">Its line height.</param>
    public WorldLabels(AssetId font, int lineHeight)
    {
        _font = font;
        _lineHeight = lineHeight;
    }

    /// <summary>The number of texts still floating.</summary>
    public int Floating => _floating.Count;

    /// <summary>Starts a text that rises from someone, such as a damage number.</summary>
    public void Float(EntityKey over, string text, Rgba color) =>
        // Hits that land together sit side by side instead of on top of each other.
        _floating.Add((over, text, color, _now, (_floating.Count(f => f.Over == over) % 3) - 1));

    /// <summary>Forgets texts that have faded.</summary>
    public void Update(double seconds)
    {
        _now += seconds;
        _floating.RemoveAll(f => _now - f.Born >= FloatSeconds);
    }

    /// <summary>The draw commands of one frame.</summary>
    /// <param name="subjects">Everyone on screen.</param>
    public DrawList Build(IEnumerable<LabelSubject> subjects)
    {
        ArgumentNullException.ThrowIfNull(subjects);

        var list = new DrawListBuilder();
        var named = new List<(int X, int Y)>();
        foreach (var subject in subjects)
        {
            _places[subject.Key] = (subject.X, subject.Top);
            var y = subject.Top - 2;
            if (subject.Health is { } health)
            {
                y -= 5;
                var left = subject.X - (BarWidth / 2);
                list.Add(
                    new DrawQuad(
                        new RectF(left - 1, y - 1, BarWidth + 2, 6),
                        new Rgba(10, 10, 14, 230),
                        SceneLayers.Overlays,
                        0
                    )
                );
                list.Add(
                    new DrawQuad(
                        new RectF(left, y, (int)Math.Ceiling(BarWidth * Math.Clamp(health, 0, 1)), 4),
                        new Rgba(214, 60, 60, 255),
                        SceneLayers.Overlays,
                        1
                    )
                );
            }

            if (subject.Name.Length > 0)
            {
                // Names that would print over each other stack upwards instead.
                var line = y - _lineHeight - 1;
                if (subject.Title.Length > 0)
                {
                    Text(list, subject.Title, subject.X, line, new Rgba(190, 200, 215, 255));
                    line -= _lineHeight;
                }

                while (
                    named.Any(other =>
                        Math.Abs(other.X - subject.X) < NameRoom && Math.Abs(other.Y - line) < _lineHeight
                    )
                )
                {
                    line -= _lineHeight;
                }

                named.Add((subject.X, line));
                Text(list, subject.Name, subject.X, line, subject.Color);
                if (subject.Mark.Length > 0)
                {
                    // "!" and "?" differ in shape, so the colour only helps.
                    var gold = subject.Mark == "?" ? new Rgba(150, 255, 150, 255) : new Rgba(255, 210, 60, 255);
                    Text(list, subject.Mark, subject.X, line - _lineHeight, gold);
                }
            }
        }

        foreach (var (over, text, color, born, column) in _floating)
        {
            // A victim that just left the screen keeps its number where it last stood.
            if (_places.TryGetValue(over, out var at))
            {
                var age = (_now - born) / FloatSeconds;
                var alpha = age < 0.6 ? 1 : (1 - age) / 0.4;
                Text(
                    list,
                    text,
                    at.X + (column * 14),
                    at.Top - (2 * _lineHeight) - 6 - (int)(Rise * age),
                    new Rgba(color.R, color.G, color.B, (byte)(255 * Math.Clamp(alpha, 0, 1)))
                );
            }
        }

        return list.Build();
    }

    // A dark copy one unit down and right keeps text readable on any ground.
    private void Text(DrawListBuilder list, string text, int x, int y, Rgba color)
    {
        list.Add(
            new DrawText(
                _font,
                text,
                new PointF(x + 1, y + 1),
                new Rgba(0, 0, 0, color.A),
                SceneLayers.Overlays,
                2,
                TextAlign.Center
            )
        );
        list.Add(new DrawText(_font, text, new PointF(x, y), color, SceneLayers.Overlays, 3, TextAlign.Center));
    }
}
