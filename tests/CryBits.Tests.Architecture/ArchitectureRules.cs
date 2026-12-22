using System.Xml.Linq;

namespace CryBits.Tests.Architecture;

/// <summary>
/// Enforces the target project graph, legacy isolation, forbidden dependencies,
/// and shared build settings. The rules are intentionally explicit: adding a new
/// target project requires registering its allowed edges here.
/// </summary>
public sealed class ArchitectureRules
{
    private static readonly IReadOnlyDictionary<string, string[]> AllowedReferences =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["CryBits.Core"] = [],
            ["CryBits.Content"] = ["CryBits.Core"],
            ["CryBits.Content.Format"] = ["CryBits.Core", "CryBits.Content"],
            ["CryBits.Content.Compiler"] = ["CryBits.Core", "CryBits.Content", "CryBits.Content.Format"],
            ["CryBits.Content.Workspace"] = ["CryBits.Core", "CryBits.Content", "CryBits.Content.Format", "CryBits.Content.Compiler"],
            ["CryBits.Content.Store"] = ["CryBits.Core", "CryBits.Content", "CryBits.Content.Format"],
            ["CryBits.Content.Service.Contracts"] = [],
            ["CryBits.Content.Client"] = ["CryBits.Core", "CryBits.Content", "CryBits.Content.Format", "CryBits.Content.Workspace", "CryBits.Content.Service.Contracts"],
            ["CryBits.Content.Service"] = ["CryBits.Core", "CryBits.Content", "CryBits.Content.Format", "CryBits.Content.Compiler", "CryBits.Content.Workspace", "CryBits.Content.Store", "CryBits.Content.Service.Contracts"],
            ["CryBits.Content.Cli"] = ["CryBits.Core", "CryBits.Content", "CryBits.Content.Format", "CryBits.Content.Compiler", "CryBits.Content.Store", "CryBits.Content.Client"],
            ["CryBits.Protocol.Schema"] = [],
            ["CryBits.CodeGen"] = ["CryBits.Protocol.Schema"],
            ["CryBits.Protocol"] = ["CryBits.Core", "CryBits.Protocol.Schema", "CryBits.CodeGen"],
            ["CryBits.Net"] = ["CryBits.Core"],
            ["CryBits.Simulation.Contracts"] = ["CryBits.Core", "CryBits.Content"],
            ["CryBits.Simulation.Movement"] = ["CryBits.Core", "CryBits.Content", "CryBits.Simulation.Contracts"],
            ["CryBits.Simulation"] = ["CryBits.Core", "CryBits.Content", "CryBits.Simulation.Contracts", "CryBits.Simulation.Movement"],
            ["CryBits.Simulation.Harness"] = ["CryBits.Core", "CryBits.Content", "CryBits.Simulation.Contracts", "CryBits.Simulation.Movement", "CryBits.Simulation"],
            ["CryBits.Modules"] = ["CryBits.Core", "CryBits.Content", "CryBits.Simulation.Contracts"],
            ["CryBits.Modules.Server"] = ["CryBits.Core", "CryBits.Modules", "CryBits.Simulation"],
            ["CryBits.Modules.Client"] = ["CryBits.Core", "CryBits.Modules", "CryBits.Input"],
            ["CryBits.Persistence"] = ["CryBits.Core", "CryBits.Content"],
            ["CryBits.Persistence.EntityFrameworkCore"] = ["CryBits.Core", "CryBits.Content", "CryBits.Persistence"],
            ["CryBits.Server"] = ["CryBits.Core", "CryBits.Content", "CryBits.Content.Store", "CryBits.Protocol", "CryBits.Net", "CryBits.Simulation.Contracts", "CryBits.Simulation", "CryBits.Persistence"],
            ["CryBits.Server.Composition"] = ["CryBits.Core", "CryBits.Content", "CryBits.Content.Format", "CryBits.Content.Store", "CryBits.Content.Client", "CryBits.Content.Service.Contracts", "CryBits.Protocol", "CryBits.Net", "CryBits.Simulation", "CryBits.Persistence", "CryBits.Persistence.EntityFrameworkCore", "CryBits.Server"],
            ["CryBits.Server.Host"] = ["CryBits.Server.Composition"],
            ["CryBits.Presentation"] = ["CryBits.Core", "CryBits.Content"],
            ["CryBits.Client.Runtime"] = ["CryBits.Core", "CryBits.Content", "CryBits.Content.Format", "CryBits.Protocol", "CryBits.Net", "CryBits.Simulation.Contracts", "CryBits.Simulation.Movement", "CryBits.Presentation", "CryBits.Audio", "CryBits.Input"],
            ["CryBits.Rendering"] = ["CryBits.Core", "CryBits.Content", "CryBits.Presentation"],
            ["CryBits.Rendering.MonoGame"] = ["CryBits.Core", "CryBits.Content", "CryBits.Presentation", "CryBits.Rendering"],
            ["CryBits.Rendering.Skia"] = ["CryBits.Core", "CryBits.Content", "CryBits.Presentation", "CryBits.Rendering"],
            ["CryBits.Audio"] = ["CryBits.Core", "CryBits.Content"],
            ["CryBits.Audio.MonoGame"] = ["CryBits.Core", "CryBits.Content", "CryBits.Audio"],
            ["CryBits.Input"] = ["CryBits.Core"],
            ["CryBits.UI"] = ["CryBits.Core", "CryBits.Content"],
            ["CryBits.Client.UI"] = ["CryBits.Core", "CryBits.Content", "CryBits.Client.Runtime", "CryBits.Presentation", "CryBits.UI"],
            ["CryBits.Client.Composition"] = ["CryBits.Core", "CryBits.Content", "CryBits.Content.Format", "CryBits.Content.Client", "CryBits.Content.Service.Contracts", "CryBits.Protocol", "CryBits.Net", "CryBits.Client.Runtime", "CryBits.Client.UI", "CryBits.UI", "CryBits.Presentation", "CryBits.Rendering", "CryBits.Rendering.MonoGame", "CryBits.Audio", "CryBits.Audio.MonoGame", "CryBits.Input", "CryBits.Simulation.Contracts"],
            ["CryBits.Client.Host"] = ["CryBits.Client.Composition", "CryBits.Client.Runtime", "CryBits.Client.UI"],
            ["CryBits.Offline.Host"] = ["CryBits.Client.Composition", "CryBits.Client.Host", "CryBits.Server.Composition", "CryBits.Server", "CryBits.Persistence", "CryBits.Core", "CryBits.Content", "CryBits.Simulation", "CryBits.Simulation.Contracts", "CryBits.Protocol", "CryBits.Net"],
            ["CryBits.Editors"] = ["CryBits.Core", "CryBits.Content", "CryBits.Content.Format", "CryBits.Content.Workspace", "CryBits.Content.Client", "CryBits.Content.Service.Contracts", "CryBits.Rendering", "CryBits.Rendering.Skia"],
        };

    private static readonly string[] ForbiddenPackages =
        ["SFML", "Iguina", "MemoryPack", "linq2db", "LiteNetLib"];

    private static readonly string[] ForbiddenSourceTokens =
        ["using SFML", "using Iguina", "MemoryPackable", "using LinqToDB", "using LiteNetLib"];

    // The only project that may use LiteNetLib.
    private const string NetworkingProject = "CryBits.Net";

    private static bool IsNetworkingPackage(string project, string package) =>
        project == NetworkingProject && package == "LiteNetLib";

    [Fact]
    public void TargetProjects_HaveRegisteredAndAllowedReferences()
    {
        var root = FindRepositoryRoot();
        var failures = new List<string>();

        foreach (var project in TargetProjects(root))
        {
            var name = Path.GetFileNameWithoutExtension(project);
            if (!AllowedReferences.TryGetValue(name, out var allowed))
            {
                failures.Add($"{name}: project is not registered in AllowedReferences.");
                continue;
            }

            foreach (var reference in ProjectReferences(project))
            {
                var referenceName = Path.GetFileNameWithoutExtension(reference);
                if (referenceName.StartsWith("CryBits.Legacy", StringComparison.Ordinal))
                {
                    failures.Add($"{name}: must not reference legacy project {referenceName}.");
                }
                else if (!allowed.Contains(referenceName, StringComparer.Ordinal))
                {
                    failures.Add($"{name}: reference to {referenceName} is not allowed by the layer graph.");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void RenderingCore_DoesNotReferenceABackendStack()
    {
        var root = FindRepositoryRoot();
        string project = Path.Combine(root, "src", "CryBits.Rendering", "CryBits.Rendering.csproj");
        var failures = new List<string>();

        foreach (var package in PackageReferences(project))
        {
            if (package.StartsWith("MonoGame", StringComparison.OrdinalIgnoreCase)
                || package.StartsWith("SkiaSharp", StringComparison.OrdinalIgnoreCase)
                || package.StartsWith("Avalonia", StringComparison.OrdinalIgnoreCase))
            {
                failures.Add($"CryBits.Rendering: must not reference the backend package {package}.");
            }
        }

        string directory = Path.GetDirectoryName(project)!;
        string[] forbiddenTokens =
        [
            "using Microsoft.Xna",
            "using SkiaSharp",
            "using Avalonia",
            "using SFML",
            "using Iguina",
        ];

        foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            foreach (var token in forbiddenTokens)
            {
                if (text.Contains(token, StringComparison.Ordinal))
                {
                    failures.Add($"{Path.GetRelativePath(root, file)}: forbidden backend token '{token}'.");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void TargetProjects_DoNotUseForbiddenPackages()
    {
        var root = FindRepositoryRoot();
        var failures = new List<string>();

        foreach (var project in TargetProjects(root))
        {
            var name = Path.GetFileNameWithoutExtension(project);
            foreach (var package in PackageReferences(project))
            {
                if (IsNetworkingPackage(name, package))
                {
                    continue;
                }

                if (ForbiddenPackages.Any(forbidden => package.StartsWith(forbidden, StringComparison.OrdinalIgnoreCase)))
                {
                    failures.Add($"{name}: forbidden package {package}.");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void TargetSources_DoNotContainForbiddenStackTokens()
    {
        var root = FindRepositoryRoot();
        var failures = new List<string>();

        foreach (var project in TargetProjects(root))
        {
            var directory = Path.GetDirectoryName(project)!;
            foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                    file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                {
                    continue;
                }

                var text = File.ReadAllText(file);
                foreach (var token in ForbiddenSourceTokens)
                {
                    if (token == "using LiteNetLib" && Path.GetFileNameWithoutExtension(project) == NetworkingProject)
                    {
                        continue;
                    }

                    if (text.Contains(token, StringComparison.Ordinal))
                    {
                        failures.Add($"{Path.GetRelativePath(root, file)}: forbidden token '{token}'.");
                    }
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void TargetProjects_DoNotUseInternalsVisibleTo()
    {
        var root = FindRepositoryRoot();
        var failures = new List<string>();

        foreach (var project in TargetProjects(root))
        {
            var text = File.ReadAllText(project);
            if (text.Contains("InternalsVisibleTo", StringComparison.Ordinal))
            {
                failures.Add($"{Path.GetRelativePath(root, project)}: product assemblies must not use InternalsVisibleTo.");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void TargetProjects_ImportStrictBuildSettings()
    {
        var root = FindRepositoryRoot();
        var failures = new List<string>();

        foreach (var project in TargetProjects(root))
        {
            var text = File.ReadAllText(project);
            if (!text.Contains("eng/Engine.Build.props", StringComparison.Ordinal) &&
                !text.Contains("eng\\Engine.Build.props", StringComparison.Ordinal))
            {
                failures.Add($"{Path.GetRelativePath(root, project)}: must import eng/Engine.Build.props.");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void EveryTargetProject_IsInTheSolution()
    {
        var root = FindRepositoryRoot();
        var solution = XDocument.Load(Path.Combine(root, "CryBits.slnx"));
        var solutionPaths = solution.Descendants("Project")
            .Select(element => element.Attribute("Path")?.Value)
            .Where(path => path is not null)
            .Select(path => Path.GetFullPath(Path.Combine(root, path!)))
            .ToHashSet(StringComparer.Ordinal);

        var failures = TargetProjects(root)
            .Where(project => !solutionPaths.Contains(project))
            .Select(project => $"{Path.GetRelativePath(root, project)} is not in CryBits.slnx.")
            .ToList();

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void AudioCoreAndInput_DoNotReferenceABackendStack()
    {
        var root = FindRepositoryRoot();
        string[] projects =
        [
            Path.Combine(root, "src", "CryBits.Audio", "CryBits.Audio.csproj"),
            Path.Combine(root, "src", "CryBits.Input", "CryBits.Input.csproj"),
        ];

        string[] forbiddenPackages = ["MonoGame", "SFML", "Iguina", "Avalonia"];
        string[] forbiddenTokens = ["using Microsoft.Xna", "using SFML", "using Iguina", "using Avalonia"];
        var failures = new List<string>();

        foreach (var project in projects)
        {
            string name = Path.GetFileNameWithoutExtension(project);

            foreach (var package in PackageReferences(project))
            {
                if (forbiddenPackages.Any(forbidden => package.StartsWith(forbidden, StringComparison.OrdinalIgnoreCase)))
                {
                    failures.Add($"{name}: must not reference the backend package {package}.");
                }
            }

            foreach (var file in SourceFiles(project))
            {
                var text = File.ReadAllText(file);
                foreach (var token in forbiddenTokens)
                {
                    if (text.Contains(token, StringComparison.Ordinal))
                    {
                        failures.Add($"{Path.GetRelativePath(root, file)}: forbidden backend token '{token}'.");
                    }
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void Input_DoesNotReferenceClientRuntimeOrSimulation()
    {
        var root = FindRepositoryRoot();
        string project = Path.Combine(root, "src", "CryBits.Input", "CryBits.Input.csproj");
        var failures = new List<string>();

        foreach (var reference in ProjectReferences(project))
        {
            if (reference.StartsWith("CryBits.Client", StringComparison.Ordinal)
                || reference.StartsWith("CryBits.Simulation", StringComparison.Ordinal))
            {
                failures.Add($"CryBits.Input: must not reference {reference}; input is neutral by ADR-041.");
            }
        }

        string[] forbiddenTokens = ["using CryBits.Client", "using CryBits.Simulation"];
        foreach (var file in SourceFiles(project))
        {
            var text = File.ReadAllText(file);
            foreach (var token in forbiddenTokens)
            {
                if (text.Contains(token, StringComparison.Ordinal))
                {
                    failures.Add($"{Path.GetRelativePath(root, file)}: forbidden layer token '{token}'.");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void UiCore_IsToolkitFreeAndBackendFree()
    {
        // CryBits.UI is the typed HUD/theme model: layout and binding must be testable headless, so it may
        // not depend on Avalonia, MonoGame, Skia, SFML, or a legacy stack.
        var root = FindRepositoryRoot();
        string project = Path.Combine(root, "src", "CryBits.UI", "CryBits.UI.csproj");
        string[] forbiddenPackages = ["Avalonia", "MonoGame", "SkiaSharp", "SFML", "Iguina"];
        string[] forbiddenTokens =
        [
            "using Avalonia",
            "using Microsoft.Xna",
            "using SkiaSharp",
            "using SFML",
            "using Iguina",
        ];
        var failures = new List<string>();

        foreach (string package in PackageReferences(project))
        {
            if (forbiddenPackages.Any(forbidden =>
                package.StartsWith(forbidden, StringComparison.OrdinalIgnoreCase)))
            {
                failures.Add($"{Path.GetFileName(project)}: must not reference the package {package}.");
            }
        }

        foreach (string reference in ProjectReferences(project))
        {
            string name = Path.GetFileNameWithoutExtension(reference);
            if (name is not ("CryBits.Core" or "CryBits.Content"))
            {
                failures.Add($"{Path.GetFileName(project)}: must not reference {name}; only Core and Content are allowed.");
            }
        }

        foreach (string file in SourceFiles(project))
        {
            string text = File.ReadAllText(file);
            foreach (string token in forbiddenTokens)
            {
                if (text.Contains(token, StringComparison.Ordinal))
                {
                    failures.Add($"{Path.GetRelativePath(root, file)}: forbidden toolkit token '{token}'.");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void ClientUi_DoesNotReferenceServerProtocolSimulationPersistenceOrABackend()
    {
        var root = FindRepositoryRoot();
        string project = Path.Combine(root, "src", "CryBits.Client.UI", "CryBits.Client.UI.csproj");
        string[] forbiddenReferences =
        [
            "CryBits.Server",
            "CryBits.Protocol",
            "CryBits.Net",
            "CryBits.Simulation",
            "CryBits.Persistence",
            "CryBits.Content.Format",
            "CryBits.Rendering",
        ];
        string[] forbiddenPackages = ["MonoGame", "SkiaSharp", "SFML", "Iguina"];
        string[] forbiddenTokens =
        [
            "using Microsoft.Xna",
            "using SkiaSharp",
            "using SFML",
            "using Iguina",
            "using CryBits.Protocol",
            "using CryBits.Simulation",
            "using CryBits.Server",
            "using CryBits.Persistence",
            "using CryBits.Rendering",
        ];
        var failures = new List<string>();

        foreach (string reference in ProjectReferences(project))
        {
            string name = Path.GetFileNameWithoutExtension(reference);
            if (forbiddenReferences.Any(forbidden =>
                name.StartsWith(forbidden, StringComparison.Ordinal)))
            {
                failures.Add($"{Path.GetFileName(project)}: must not reference {name}.");
            }
        }

        foreach (string package in PackageReferences(project))
        {
            if (forbiddenPackages.Any(forbidden =>
                package.StartsWith(forbidden, StringComparison.OrdinalIgnoreCase)))
            {
                failures.Add($"{Path.GetFileName(project)}: must not reference the package {package}.");
            }
        }

        foreach (string file in SourceFiles(project))
        {
            string text = File.ReadAllText(file);
            foreach (string token in forbiddenTokens)
            {
                if (text.Contains(token, StringComparison.Ordinal))
                {
                    failures.Add($"{Path.GetRelativePath(root, file)}: forbidden layer token '{token}'.");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static string[] TargetProjects(string root) =>
        Directory.EnumerateFiles(Path.Combine(root, "src"), "CryBits.*.csproj", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}legacy{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToArray();

    private static string[] ProjectReferences(string project) =>
        XDocument.Load(project).Descendants("ProjectReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(value => value is not null)
            .Select(value => Path.GetFileName(value!))
            .ToArray();

    private static string[] PackageReferences(string project) =>
        XDocument.Load(project).Descendants("PackageReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(value => value is not null)
            .ToArray()!;

    private static IEnumerable<string> SourceFiles(string project)
    {
        string directory = Path.GetDirectoryName(project)!;

        return Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Where(file =>
                !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
                !file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
    }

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
