using ArchUnitNET.Domain;
using ArchUnitNET.Loader;
using Mono.Cecil;

namespace CryBits.Architecture.Tests;

/// <summary>
/// No folder uses another folder that leads back to it. The links that broke this rule when the test was
/// written are in <c>KnownCircles.txt</c>. That list may only get shorter.
/// </summary>
public sealed class FolderCircleTests
{
    private const string UpdateVariable = "CRYBITS_UPDATE_CIRCLES";

    /// <summary>Compares the links inside circles, read from the compiled code, with the known ones.</summary>
    [Fact]
    public void No_new_link_closes_a_circle_between_folders()
    {
        var root = ArchitectureRules.FindRepositoryRoot();
        var knownPath = Path.Combine(root, "tests", "CryBits.Architecture.Tests", "KnownCircles.txt");
        var found = new SortedDictionary<string, string>(StringComparer.Ordinal);

        foreach (var project in ArchitectureRules.TargetProjects(root))
        {
            var name = Path.GetFileNameWithoutExtension(project);
            foreach (var (from, to, example) in LinksInCircles(name, ArchitectureRules.CompiledPath(root, project)))
            {
                found.Add($"{name}: {from} -> {to}", example);
            }
        }

        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            File.WriteAllLines(knownPath, found.Keys);
        }

        var known = File.ReadAllLines(knownPath).ToHashSet(StringComparer.Ordinal);
        string[] added =
        [
            .. found.Where(link => !known.Contains(link.Key)).Select(link => $"{link.Key}   ({link.Value})"),
        ];
        string[] gone = [.. known.Where(link => !found.ContainsKey(link)).Order(StringComparer.Ordinal)];

        Assert.True(
            added.Length == 0,
            "These links close a circle. Move the shared code to the lower folder, or raise an event:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, added)
        );
        Assert.True(
            gone.Length == 0,
            "These circles are gone. Delete their lines from KnownCircles.txt:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, gone)
        );
    }

    private static IEnumerable<(string From, string To, string Example)> LinksInCircles(string project, string assembly)
    {
        var architecture = Load(assembly);

        var links = new Dictionary<string, SortedDictionary<string, string>>(StringComparer.Ordinal);

        foreach (var type in architecture.Types)
        {
            if (Folder(project, type) is not { } from)
            {
                continue;
            }

            foreach (var dependency in type.Dependencies)
            {
                // A generic parameter is not a type of any folder. ArchUnitNET mixes up the parameters of generic
                // methods that look alike, which would add links that the code does not have.
                if (
                    dependency.Target is not ArchUnitNET.Domain.GenericParameter
                    && Folder(project, dependency.Target) is { } to
                    && to != from
                )
                {
                    if (!links.TryGetValue(from, out var targets))
                    {
                        links[from] = targets = [with(StringComparer.Ordinal)];
                    }

                    targets.TryAdd(to, $"{type.Name} uses {dependency.Target.Name}");
                }
            }
        }

        return from link in links
            from target in link.Value
            where Reaches(links, target.Key, link.Key)
            select (link.Key, target.Key, target.Value);
    }

    /// <summary>The types of one compiled project.</summary>
    internal static ArchUnitNET.Domain.Architecture Load(string assembly)
    {
        var copy = Directory.CreateTempSubdirectory("crybits-circles-");
        try
        {
            WriteReadableCopy(assembly, Path.Combine(copy.FullName, Path.GetFileName(assembly)));
            return new ArchLoader().LoadFilteredDirectory(copy.FullName, Path.GetFileName(assembly)).Build();
        }
        finally
        {
            copy.Delete(recursive: true);
        }
    }

    // ArchUnitNET throws on a method without a visibility. Avalonia's XAML compiler makes such methods.
    private static void WriteReadableCopy(string assembly, string target)
    {
        var resolver = new DefaultAssemblyResolver();
        // Writing needs the enum types of default values, and some sit only beside another project's output.
        var output = Path.GetDirectoryName(assembly)!;
        foreach (var project in Directory.GetDirectories(Path.GetFullPath(Path.Combine(output, "..", ".."))))
        {
            var directory = Path.Combine(project, Path.GetFileName(output));
            if (Directory.Exists(directory))
            {
                resolver.AddSearchDirectory(directory);
            }
        }

        resolver.AddSearchDirectory(output);
        using var module = ModuleDefinition.ReadModule(assembly, new ReaderParameters { AssemblyResolver = resolver });
        foreach (
            var method in module
                .GetTypes()
                .SelectMany(type => type.Methods)
                .Where(method => method.IsCompilerControlled)
        )
        {
            method.IsAssembly = true;
        }

        module.Write(target);
    }

    private static bool Reaches(Dictionary<string, SortedDictionary<string, string>> links, string start, string goal)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { start };
        var next = new Stack<string>([start]);
        while (next.TryPop(out var folder))
        {
            if (folder == goal)
            {
                return true;
            }

            if (links.TryGetValue(folder, out var targets))
            {
                foreach (var target in targets.Keys.Where(seen.Add))
                {
                    next.Push(target);
                }
            }
        }

        return false;
    }

    // The first part of the namespace after the project's: the folder of the feature or of the machinery.
    private static string? Folder(string project, IType type)
    {
        var space = type.Namespace?.FullName ?? string.Empty;
        return space.StartsWith(project + ".", StringComparison.Ordinal)
            ? space[(project.Length + 1)..].Split('.')[0]
            : null;
    }
}
