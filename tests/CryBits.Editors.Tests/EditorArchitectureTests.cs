using System.Xml.Linq;
using Xunit;

namespace CryBits.Editors.Tests;

/// <summary>
/// The editor boundary: no server, protocol, net, simulation, persistence, client runtime, or forbidden
/// backend stack.
/// </summary>
public sealed class EditorArchitectureTests
{
    [Fact]
    public void EditorsProject_ReferencesOnlyTheAllowedEdges()
    {
        string root = FindRepositoryRoot();
        string project = Path.Combine(root, "src", "CryBits.Editors", "CryBits.Editors.csproj");
        string[] references = XDocument.Load(project)
            .Descendants("ProjectReference")
            .Select(element => Path.GetFileNameWithoutExtension(element.Attribute("Include")!.Value))
            .ToArray();

        string[] allowed =
        [
            "CryBits.Core",
            "CryBits.Content",
            "CryBits.Content.Format",
            "CryBits.Content.Workspace",
            "CryBits.Content.Client",
            "CryBits.Content.Compiler",
        ];

        Assert.All(references, reference => Assert.Contains(reference, allowed));
    }

    [Fact]
    public void EditorsProject_DoesNotReferenceForbiddenPackages()
    {
        string root = FindRepositoryRoot();
        string project = Path.Combine(root, "src", "CryBits.Editors", "CryBits.Editors.csproj");
        string[] packages = XDocument.Load(project)
            .Descendants("PackageReference")
            .Select(element => element.Attribute("Include")!.Value)
            .ToArray();

        string[] forbidden = ["SFML", "Iguina", "MemoryPack", "linq2db", "LiteNetLib"];
        Assert.All(
            packages,
            package => Assert.DoesNotContain(
                forbidden,
                prefix => package.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void EditorSources_DoNotContainForbiddenStackOrLayerTokens()
    {
        string root = FindRepositoryRoot();
        string directory = Path.Combine(root, "src", "CryBits.Editors");
        string[] forbidden =
        [
            "using SFML",
            "using Iguina",
            "MemoryPack",
            "using CryBits.Server",
            "using CryBits.Protocol",
            "using CryBits.Net",
            "using CryBits.Simulation",
            "using CryBits.Persistence",
            "using CryBits.Client.Runtime",
        ];

        var failures = new List<string>();
        foreach (string file in SourceFiles(directory))
        {
            string text = File.ReadAllText(file);
            foreach (string token in forbidden)
            {
                if (text.Contains(token, StringComparison.Ordinal))
                {
                    failures.Add($"{Path.GetRelativePath(root, file)}: forbidden token '{token}'.");
                }
            }
        }

        Assert.Empty(failures);
    }

    [Fact]
    public void EditorsProject_IsRegisteredInTheSolution()
    {
        string root = FindRepositoryRoot();
        string solution = File.ReadAllText(Path.Combine(root, "CryBits.slnx"));

        Assert.Contains("src/CryBits.Editors/CryBits.Editors.csproj", solution, StringComparison.Ordinal);
        Assert.Contains("tests/CryBits.Editors.Tests/CryBits.Editors.Tests.csproj", solution, StringComparison.Ordinal);
    }

    private static IEnumerable<string> SourceFiles(string directory) =>
        Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(directory, "*.axaml", SearchOption.AllDirectories))
            .Where(file =>
                !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "CryBits.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate the repository root (CryBits.slnx).");
    }
}
