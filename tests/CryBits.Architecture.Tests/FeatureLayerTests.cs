using System.Text.RegularExpressions;

namespace CryBits.Architecture.Tests;

/// <summary>
/// The simulation's feature folders are layered. A feature uses the layers below it and its own layer, and
/// no two features use each other, directly or through others.
/// </summary>
public sealed partial class FeatureLayerTests
{
    private static readonly IReadOnlyDictionary<string, int> Layers = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["Common"] = 1,
        ["Chat"] = 1,
        ["Maps"] = 1,
        ["Vitals"] = 1,

        ["Combat"] = 2,
        ["Equipment"] = 2,
        ["GroundItems"] = 2,
        ["Hotbar"] = 2,
        ["Inventory"] = 2,
        ["Movement"] = 2,
        ["Progression"] = 2,
        ["Statuses"] = 2,
        ["Ai"] = 3,
        ["Death"] = 3,
        ["Spawning"] = 3,
        ["Spells"] = 3,
        ["Dialogues"] = 4,
        ["Events"] = 4,
        ["Quests"] = 4,
        ["Shops"] = 4,
    };

    // The engine's machinery under the features, and what every feature builds on.
    private static readonly HashSet<string> Shared =
        ["Buffers", "Conditions", "Ecs", "Effects", "Formulas", "History", "Modules", "Party", "Scheduling", "Snapshots", "Trade", "Variables", "Zones", "bin", "obj"];

    [Fact]
    public void Features_use_only_their_own_layer_and_below_and_never_in_a_circle()
    {
        var links = Links();
        var failures = new List<string>();

        foreach (var (from, targets) in links)
        {
            failures.AddRange(targets
                .Where(target => Layers[target.Key] > Layers[from])
                .Select(target => $"{from} uses {target.Key} above it ({target.Value})."));
        }

        var done = new HashSet<string>(StringComparer.Ordinal);
        var path = new List<string>();
        void Walk(string feature)
        {
            var seen = path.IndexOf(feature);
            if (seen >= 0)
            {
                failures.Add($"Circle: {string.Join(" -> ", path.Skip(seen))} -> {feature}.");
                return;
            }

            if (done.Contains(feature))
            {
                return;
            }

            path.Add(feature);
            foreach (var target in links.GetValueOrDefault(feature)?.Keys ?? Enumerable.Empty<string>())
            {
                Walk(target);
            }

            path.RemoveAt(path.Count - 1);
            done.Add(feature);
        }

        foreach (var feature in Layers.Keys)
        {
            Walk(feature);
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    // Which features each feature names in code, with one example. Comments and strings do not count.
    private static Dictionary<string, Dictionary<string, string>> Links()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CryBits.slnx")))
        {
            directory = directory.Parent;
        }

        var simulation = Path.Combine(directory!.FullName, "src", "CryBits.Simulation");
        var files = Directory.GetDirectories(simulation)
            .Where(folder => !Shared.Contains(Path.GetFileName(folder)))
            .SelectMany(folder => Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories))
            // Its constants are spelled like types and refer to none.
            .Where(file => Path.GetFileName(file) != "SystemNames.cs")
            .Select(file => (
                Feature: Path.GetRelativePath(simulation, file).Split(Path.DirectorySeparatorChar)[0],
                Name: Path.GetFileName(file),
                Code: Qualifier().Replace(CommentsAndStrings().Replace(File.ReadAllText(file), string.Empty), string.Empty)))
            .ToArray();

        var unknown = files.Select(file => file.Feature).Where(feature => !Layers.ContainsKey(feature)).Distinct().ToArray();
        Assert.True(unknown.Length == 0, $"Give these features a layer: {string.Join(", ", unknown)}.");

        var declared = files
            .SelectMany(file => Declaration().Matches(file.Code).Select(match => (Type: match.Groups[1].Value, file.Feature)))
            .GroupBy(found => found.Type, StringComparer.Ordinal)
            .Where(group => group.Select(found => found.Feature).Distinct().Count() == 1)
            .ToDictionary(group => group.Key, group => group.First().Feature, StringComparer.Ordinal);

        var links = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var (feature, name, code) in files)
        {
            foreach (Match word in Identifier().Matches(code))
            {
                if (declared.TryGetValue(word.Value, out var owner) && owner != feature)
                {
                    links.TryAdd(feature, new(StringComparer.Ordinal));
                    links[feature].TryAdd(owner, $"{word.Value} in {name}");
                }
            }
        }

        return links;
    }

    // "Movement.MovementSystem" and its full name are the type itself, not a member of something.
    [GeneratedRegex(@"(?:CryBits\.Simulation\.|(?<![\w.]))(?:Ai|Chat|Combat|Common|Death|Dialogues|Equipment|Events|GroundItems|History|Hotbar|Inventory|Maps|Movement|Party|Progression|Quests|Shops|Spawning|Spells|Statuses|Trade|Vitals)\.(?=[A-Z])")]
    private static partial Regex Qualifier();

    [GeneratedRegex("""//[^\n]*|"(\\.|[^"\\\n])*" """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex CommentsAndStrings();

    [GeneratedRegex(@"\b(?:class|interface|enum|record\s+struct|record\s+class|record|struct)\s+([A-Z]\w+)")]
    private static partial Regex Declaration();

    // A name after a dot is a member, such as Vitals.Hp, not the type.
    [GeneratedRegex(@"(?<![\w.])[A-Z]\w+")]
    private static partial Regex Identifier();
}
