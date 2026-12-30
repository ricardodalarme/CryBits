using System.Globalization;
using CryBits.Content.Formulas;
using CryBits.Content.Rules;

namespace CryBits.Editor.Panels.Rules;

/// <summary>The experience each level needs.</summary>
public sealed class ExperienceCurveViewModel : ViewModelBase
{
    /// <summary>One point per level.</summary>
    public IReadOnlyList<FormulaSamplePoint> Points
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    /// <summary>The top of the graph, such as <c>114k</c>.</summary>
    public string Highest
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>The level at the right end.</summary>
    public int LastLevel
    {
        get;
        private set => SetProperty(ref field, value);
    } = 1;

    internal void Load(GameRules rules)
    {
        var progression = rules.Progression;
        var points = new FormulaSamplePoint[Math.Max(1, progression.MaxLevel)];
        for (var level = 1; level <= points.Length; level++)
        {
            points[level - 1] = new(level, ExperienceCurve.ExperienceForLevel(in progression, level), false);
        }

        Points = points;
        LastLevel = points.Length;
        Highest = Short(points.Max(static point => point.Value));
    }

    private static string Short(long value) =>
        value switch
        {
            >= 1_000_000 => (value / 1_000_000).ToString(CultureInfo.InvariantCulture) + "M",
            >= 10_000 => (value / 1000).ToString(CultureInfo.InvariantCulture) + "k",
            _ => value.ToString(CultureInfo.InvariantCulture),
        };
}
