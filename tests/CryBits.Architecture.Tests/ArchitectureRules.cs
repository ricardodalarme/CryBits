using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace CryBits.Architecture.Tests;

/// <summary>
/// Enforces the layer boundaries. The rules are intentionally explicit: a new project has to be registered
/// here with the projects it may use.
/// </summary>
public sealed class ArchitectureRules
{
    // The CryBits projects each project may use, checked against both its project file and its compiled
    // assembly, so a type that arrives through another project's reference counts too.
    private static readonly Dictionary<string, string[]> AllowedReferences = new(StringComparer.Ordinal)
    {
        ["CryBits.Core"] = [],
        ["CryBits.Processes"] = [],
        ["CryBits.Content"] = ["CryBits.Core"],
        ["CryBits.Content.Pipeline"] = ["CryBits.Core", "CryBits.Content"],
        ["CryBits.Contracts"] = ["CryBits.Core", "CryBits.Content", "CryBits.CodeGen"],
        ["CryBits.CodeGen"] = [],
        ["CryBits.Networking"] = ["CryBits.Core", "CryBits.Content", "CryBits.Contracts", "CryBits.CodeGen"],
        ["CryBits.Simulation"] = ["CryBits.Core", "CryBits.Content", "CryBits.Contracts"],
        ["CryBits.Gameplay.Shared"] = ["CryBits.Core", "CryBits.Content", "CryBits.Contracts", "CryBits.CodeGen"],
        ["CryBits.Gameplay.Server"] =
        [
            "CryBits.Core",
            "CryBits.Content",
            "CryBits.Contracts",
            "CryBits.Gameplay.Shared",
            "CryBits.Simulation",
        ],
        ["CryBits.Testing"] =
        [
            "CryBits.Core",
            "CryBits.Content",
            "CryBits.Contracts",
            "CryBits.Simulation",
            "CryBits.Gameplay.Shared",
            "CryBits.Gameplay.Server",
        ],
        ["CryBits.Persistence"] = ["CryBits.Core", "CryBits.Content"],
        ["CryBits.Server"] =
        [
            "CryBits.Core",
            "CryBits.Content",
            "CryBits.Contracts",
            "CryBits.Networking",
            "CryBits.Simulation",
            "CryBits.Gameplay.Shared",
            "CryBits.Gameplay.Server",
            "CryBits.Persistence",
        ],
        ["CryBits.Server.App"] = ["CryBits.Core", "CryBits.Server"],
        ["CryBits.Rendering"] = ["CryBits.Core", "CryBits.Content", "CryBits.Contracts"],
        ["CryBits.Client"] =
        [
            "CryBits.Core",
            "CryBits.Content",
            "CryBits.Contracts",
            "CryBits.Gameplay.Shared",
            "CryBits.Networking",
            "CryBits.Rendering",
        ],
        ["CryBits.Client.Desktop"] = ["CryBits.Core", "CryBits.Client", "CryBits.Processes"],
        ["CryBits.Editor"] =
        [
            "CryBits.Core",
            "CryBits.Processes",
            "CryBits.Content",
            "CryBits.Content.Pipeline",
            "CryBits.Contracts",
            "CryBits.Gameplay.Shared",
            "CryBits.Rendering",
        ],
        ["CryBits.Cli"] =
        [
            "CryBits.Core",
            "CryBits.Processes",
            "CryBits.Content",
            "CryBits.Content.Pipeline",
            "CryBits.Contracts",
            "CryBits.Rendering",
            "CryBits.Client",
            "CryBits.Persistence",
            "CryBits.Server",
            "CryBits.Networking",
            "CryBits.Gameplay.Shared",
            "CryBits.Gameplay.Server",
        ],
    };

    // Which projects may use each third-party stack, by the start of its assembly name.
    private static readonly (string Assembly, string[] Projects)[] Stacks =
    [
        ("LiteNetLib", ["CryBits.Networking"]),
        ("MonoGame", ["CryBits.Client", "CryBits.Client.Desktop"]),
        // A plain C library with no MonoGame types: the editor plays sounds with it (ADR-092).
        ("MonoGame.Library.OpenAL", ["CryBits.Client", "CryBits.Client.Desktop", "CryBits.Editor"]),
        ("Gum", ["CryBits.Client"]),
        ("KernSmith", ["CryBits.Client"]),
        ("Avalonia", ["CryBits.Editor"]),
        ("SkiaSharp", ["CryBits.Editor", "CryBits.Content.Pipeline"]),
        ("Microsoft.EntityFrameworkCore", ["CryBits.Persistence"]),
        ("Npgsql", ["CryBits.Persistence"]),
        ("Microsoft.Data.Sqlite", ["CryBits.Persistence"]),
    ];

    // The only project that may use LiteNetLib (ADR-063).
    private const string NetworkingProject = "CryBits.Networking";

    [Fact]
    public void CompiledAssemblies_RespectTheBoundaries()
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

            foreach (var reference in CompiledReferences(root, project))
            {
                // The CLI's assembly is named for the command a user types.
                var referenceName = reference == "crybits" ? "CryBits.Cli" : reference;
                if (
                    referenceName.StartsWith("CryBits.", StringComparison.Ordinal)
                    && !allowed.Contains(referenceName, StringComparer.Ordinal)
                )
                {
                    failures.Add($"{name}: uses {referenceName}, which the layer graph does not allow.");
                }

                failures.AddRange(
                    Stacks
                        .Where(stack => reference.StartsWith(stack.Assembly, StringComparison.Ordinal))
                        // The most specific entry decides.
                        .OrderByDescending(static stack => stack.Assembly.Length)
                        .Take(1)
                        .Where(stack => !stack.Projects.Contains(name, StringComparer.Ordinal))
                        .Select(_ => $"{name}: must not use {reference}.")
                );
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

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
                if (!allowed.Contains(referenceName, StringComparer.Ordinal))
                {
                    failures.Add($"{name}: reference to {referenceName} is not allowed by the layer graph.");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void Core_DoesNotUseProcessesOrSockets()
    {
        var root = FindRepositoryRoot();
        var project = Project(root, "CryBits.Core");
        var failures = new List<string>();

        string[] forbiddenTokens = ["System.Diagnostics.Process", "ProcessStartInfo", "System.Net.Sockets"];
        foreach (var file in SourceFiles(project))
        {
            var text = File.ReadAllText(file);
            foreach (var token in forbiddenTokens)
            {
                if (text.Contains(token, StringComparison.Ordinal))
                {
                    failures.Add($"{Path.GetRelativePath(root, file)}: forbidden token '{token}'.");
                }
            }
        }

        using (var stream = File.OpenRead(CompiledPath(root, project)))
        using (var portable = new PEReader(stream))
        {
            var metadata = portable.GetMetadataReader();
            foreach (var handle in metadata.TypeReferences)
            {
                var reference = metadata.GetTypeReference(handle);
                var ns = metadata.GetString(reference.Namespace);
                var name = metadata.GetString(reference.Name);
                if (
                    ns == "System.Net.Sockets"
                    || (ns == "System.Diagnostics" && (name == "Process" || name == "ProcessStartInfo"))
                )
                {
                    failures.Add($"CryBits.Core: compiled assembly must not reference {ns}.{name}.");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void RenderingCore_DoesNotReferenceABackendStack()
    {
        var root = FindRepositoryRoot();
        var project = Project(root, "CryBits.Rendering");
        var failures = new List<string>();

        foreach (var package in PackageReferences(project))
        {
            if (
                package.StartsWith("MonoGame", StringComparison.OrdinalIgnoreCase)
                || package.StartsWith("SkiaSharp", StringComparison.OrdinalIgnoreCase)
                || package.StartsWith("Avalonia", StringComparison.OrdinalIgnoreCase)
            )
            {
                failures.Add($"CryBits.Rendering: must not reference the backend package {package}.");
            }
        }

        var directory = Path.GetDirectoryName(project)!;
        string[] forbiddenTokens = ["using Microsoft.Xna", "using SkiaSharp", "using Avalonia"];

        foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
        {
            if (
                file.Contains(
                    $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                    StringComparison.Ordinal
                )
                || file.Contains(
                    $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                    StringComparison.Ordinal
                )
            )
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
    public void OnlyTheNetworkingProject_UsesLiteNetLib()
    {
        var root = FindRepositoryRoot();
        var failures = new List<string>();

        foreach (var project in TargetProjects(root))
        {
            var name = Path.GetFileNameWithoutExtension(project);
            if (name == NetworkingProject)
            {
                continue;
            }

            if (PackageReferences(project).Contains("LiteNetLib", StringComparer.OrdinalIgnoreCase))
            {
                failures.Add($"{name}: must not reference LiteNetLib.");
            }

            failures.AddRange(
                SourceFiles(project)
                    .Where(file => File.ReadAllText(file).Contains("using LiteNetLib", StringComparison.Ordinal))
                    .Select(file => $"{Path.GetRelativePath(root, file)}: must not use LiteNetLib.")
            );
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void Enums_HaveOneDeclarationEach()
    {
        var root = FindRepositoryRoot();
        var declarations = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        var sources = new[] { Path.Combine(root, "src"), Path.Combine(root, "tests", "CryBits.Testing") }.SelectMany(
            directory => Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
        );

        foreach (var file in sources)
        {
            if (
                file.Contains(
                    $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                    StringComparison.Ordinal
                )
                || file.Contains(
                    $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                    StringComparison.Ordinal
                )
            )
            {
                continue;
            }

            foreach (var line in File.ReadLines(file))
            {
                var match = Regex.Match(line, @"^\s*public\s+enum\s+([A-Za-z0-9_]+)");
                if (!match.Success)
                {
                    continue;
                }

                var name = match.Groups[1].Value;
                if (!declarations.TryGetValue(name, out var files))
                {
                    files = [];
                    declarations.Add(name, files);
                }

                files.Add(Path.GetRelativePath(root, file));
            }
        }

        var failures = declarations
            .Where(entry => entry.Value.Count > 1)
            .Select(entry => $"{entry.Key} is declared {entry.Value.Count} times: {string.Join(", ", entry.Value)}")
            .ToList();

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void ArchitectureReadme_ProjectGraph_MatchesProjectReferences()
    {
        var root = FindRepositoryRoot();
        var readme = File.ReadAllText(
            Path.Combine(root, "website", "src", "content", "docs", "architecture", "index.md")
        );
        var heading = readme.IndexOf("## Projects", StringComparison.Ordinal);
        Assert.True(heading >= 0, "website/src/content/docs/architecture/index.md has no Projects section.");
        var fence = readme.IndexOf("```mermaid", heading, StringComparison.Ordinal);
        Assert.True(fence >= 0, "The Projects section has no mermaid graph.");
        var bodyStart = readme.IndexOf('\n', fence) + 1;
        var end = readme.IndexOf("```", bodyStart, StringComparison.Ordinal);
        var block = readme[bodyStart..end];

        var nodes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (
            var match in Regex
                .Matches(block, @"^\s*([A-Za-z0-9_]+)\[""([A-Za-z0-9_.]+)", RegexOptions.Multiline)
                .Cast<Match>()
        )
        {
            // Graph labels are the short project name; every product project is CryBits.<Label>.
            nodes[match.Groups[1].Value] = "CryBits." + match.Groups[2].Value;
        }

        var documented = new HashSet<(string From, string To)>();
        foreach (
            var match in Regex
                .Matches(block, @"^\s*([A-Za-z0-9_]+)\s*-->\s*([A-Za-z0-9_]+)\s*$", RegexOptions.Multiline)
                .Cast<Match>()
        )
        {
            var from = nodes.TryGetValue(match.Groups[1].Value, out var fromName) ? fromName : match.Groups[1].Value;
            var to = nodes.TryGetValue(match.Groups[2].Value, out var toName) ? toName : match.Groups[2].Value;
            documented.Add((from, to));
        }

        var projects = TargetProjects(root);
        var names = projects.Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.Ordinal);
        var actual = new HashSet<(string From, string To)>();
        foreach (var project in projects)
        {
            var from = Path.GetFileNameWithoutExtension(project);
            foreach (var reference in ProjectReferences(project))
            {
                var to = Path.GetFileNameWithoutExtension(reference);
                if (names.Contains(to))
                {
                    actual.Add((from, to));
                }
            }
        }

        var missing = string.Join(", ", actual.Except(documented).Order().Select(edge => $"{edge.From} -> {edge.To}"));
        var unexpected = string.Join(
            ", ",
            documented.Except(actual).Order().Select(edge => $"{edge.From} -> {edge.To}")
        );
        Assert.True(
            actual.SetEquals(documented),
            $"The architecture graph does not match the csproj references. Missing: [{missing}]. Not referenced: [{unexpected}]."
        );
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
                failures.Add(
                    $"{Path.GetRelativePath(root, project)}: product assemblies must not use InternalsVisibleTo."
                );
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void EveryTargetProject_IsInTheSolution()
    {
        var root = FindRepositoryRoot();
        var solution = XDocument.Load(Path.Combine(root, "CryBits.slnx"));
        var solutionPaths = solution
            .Descendants("Project")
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
    public void Sample_module_parts_keep_the_shared_server_client_boundaries()
    {
        var root = FindRepositoryRoot();
        var shared = Path.Combine(
            root,
            "samples",
            "StarterGame",
            "modules",
            "MiningModule",
            "Mining.Shared",
            "Mining.Shared.csproj"
        );
        var server = Path.Combine(
            root,
            "samples",
            "StarterGame",
            "modules",
            "MiningModule",
            "Mining.Server",
            "Mining.Server.csproj"
        );
        var client = Path.Combine(
            root,
            "samples",
            "StarterGame",
            "modules",
            "MiningModule",
            "Mining.Client",
            "Mining.Client.csproj"
        );

        var sharedReferences = CompiledReferences(root, shared);
        var serverReferences = CompiledReferences(root, server);
        var clientReferences = CompiledReferences(root, client);

        Assert.DoesNotContain("CryBits.Simulation", sharedReferences);
        Assert.DoesNotContain("CryBits.Client", sharedReferences);
        Assert.Contains("CryBits.Simulation", serverReferences);
        Assert.DoesNotContain("CryBits.Client", serverReferences);
        Assert.DoesNotContain("CryBits.Gameplay.Server", sharedReferences);
        Assert.Contains("CryBits.Gameplay.Server", serverReferences);
        Assert.Contains("CryBits.Client", clientReferences);
        Assert.DoesNotContain("CryBits.Simulation", clientReferences);
        Assert.DoesNotContain("CryBits.Gameplay.Server", clientReferences);
        Assert.DoesNotContain("Mining.Server", clientReferences);
    }

    // Only the startup, save and moderation folders compose or implement the built-in gameplay.
    [Fact]
    public void OnlySetupSavingAndModerationInTheServer_UseTheServerGameplay()
    {
        var found = FilesNaming(FindRepositoryRoot(), "CryBits.Server", "Gameplay.Server");
        string[] allowed = ["Setup/", "Saving/", "Moderation/"];
        var outside = found
            .Where(file => !allowed.Any(folder => file.StartsWith(folder, StringComparison.Ordinal)))
            .ToArray();

        Assert.True(
            outside.Length == 0,
            "Only Setup, Saving and Moderation files in the server may name Gameplay.Server:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, outside)
        );
    }

    // The files of a project whose code, comments aside, names a namespace.
    private static string[] FilesNaming(string root, string project, string name)
    {
        var directory = Path.GetDirectoryName(Project(root, project))!;
        return
        [
            .. SourceFiles(Project(root, project))
                .Where(file =>
                    Regex.IsMatch(
                        Regex.Replace(File.ReadAllText(file), "//.*", string.Empty),
                        $@"\b{Regex.Escape(name)}(?=[.;])"
                    )
                )
                .Select(file => Path.GetRelativePath(directory, file).Replace('\\', '/'))
                .Order(StringComparer.Ordinal),
        ];
    }

    [Fact]
    public void Input_IsNeutral()
    {
        var root = FindRepositoryRoot();
        var folder = Path.Combine(root, "src", "CryBits.Client", "Input");
        var files = Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories);
        Assert.NotEmpty(files);

        // Input is neutral by ADR-041: no backend and nothing from the rest of the client or the simulation.
        string[] forbiddenTokens =
        [
            "using Microsoft.Xna",
            "using Avalonia",
            "using CryBits.Client",
            "using CryBits.Simulation",
            "using CryBits.Contracts",
            "using CryBits.Gameplay",
        ];

        var failures = files
            .SelectMany(file =>
                forbiddenTokens
                    .Where(token => File.ReadAllText(file).Contains(token, StringComparison.Ordinal))
                    .Select(token => $"{Path.GetRelativePath(root, file)}: forbidden token '{token}'.")
            )
            .ToList();

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void Client_HasNoSourceFileInItsRoot()
    {
        var client = Path.Combine(FindRepositoryRoot(), "src", "CryBits.Client");

        Assert.Empty(Directory.GetFiles(client, "*.cs", SearchOption.TopDirectoryOnly).Select(Path.GetFileName));
    }

    // A client window is independent: windows must not reference each other. What two windows share belongs
    // in Screens/ or a ScreenPart state class.
    [Fact]
    public void ClientWindows_DoNotUseEachOther()
    {
        var root = FindRepositoryRoot();
        var architecture = FolderCircleTests.Load(CompiledPath(root, Project(root, "CryBits.Client")));
        var windows = architecture
            .Classes.Where(cls =>
                cls.IsAbstract != true
                && cls.InheritedClasses.Any(baseClass => baseClass.FullName == "CryBits.Client.Screens.ClientWindow")
            )
            .ToDictionary(cls => cls.FullName, StringComparer.Ordinal);

        Assert.True(windows.Count > 10, $"Expected more than 10 ClientWindow subclasses, found {windows.Count}.");

        var failures = new List<string>();
        foreach (var (windowFullName, window) in windows.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var nestedPrefix = windowFullName + "+";
            var ownedTypes = architecture.Types.Where(type =>
                type.FullName == windowFullName || type.FullName.StartsWith(nestedPrefix, StringComparison.Ordinal)
            );

            foreach (var type in ownedTypes)
            {
                foreach (var dependency in type.Dependencies)
                {
                    if (dependency.Target is ArchUnitNET.Domain.GenericParameter)
                    {
                        continue;
                    }

                    var targetFullName = dependency.Target.FullName;
                    foreach (var (otherFullName, otherWindow) in windows)
                    {
                        if (
                            otherFullName != windowFullName
                            && (
                                targetFullName == otherFullName
                                || targetFullName.StartsWith(otherFullName + "+", StringComparison.Ordinal)
                            )
                        )
                        {
                            failures.Add(
                                $"{window.Name} references {otherWindow.Name} ({type.Name} uses {dependency.Target.Name})."
                            );
                        }
                    }
                }
            }
        }

        var distinct = failures.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        Assert.True(distinct.Length == 0, string.Join(Environment.NewLine, distinct));
    }

    /// <summary>
    /// Contract and content hashes omit namespaces so moving folders does not change formats; two distinct
    /// public top-level types in <c>src/</c> must therefore never share a simple metadata name (generic arity
    /// suffixes such as <c>Result</c> vs <c>Result`1</c> are distinct).
    /// </summary>
    [Fact]
    public void PublicTopLevelTypes_HaveUniqueSimpleNames()
    {
        var root = FindRepositoryRoot();
        var seen = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var project in TargetProjects(root))
        {
            using var stream = File.OpenRead(CompiledPath(root, project));
            using var portable = new PEReader(stream);
            var metadata = portable.GetMetadataReader();
            foreach (var handle in metadata.TypeDefinitions)
            {
                var type = metadata.GetTypeDefinition(handle);
                if (
                    type.IsNested
                    || (type.Attributes & System.Reflection.TypeAttributes.VisibilityMask)
                        != System.Reflection.TypeAttributes.Public
                )
                {
                    continue;
                }

                var name = metadata.GetString(type.Name);
                var ns = metadata.GetString(type.Namespace);
                if (name == "Program" && string.IsNullOrEmpty(ns))
                {
                    continue;
                }

                var fullName = $"{ns}.{name}";
                if (!seen.TryGetValue(name, out var owners))
                {
                    seen[name] = owners = [];
                }

                owners.Add(fullName);
            }
        }

        var duplicates = seen.Where(static pair => pair.Value.Count > 1)
            .OrderBy(static pair => pair.Key, StringComparer.Ordinal)
            .Select(static pair => $"{pair.Key}: {string.Join(", ", pair.Value)}")
            .ToArray();

        Assert.True(duplicates.Length == 0, string.Join(Environment.NewLine, duplicates));
    }

    [Fact]
    public void AuthoritativeAssemblies_AreDeterministicAndIntegerOnly()
    {
        var root = FindRepositoryRoot();
        string[] projects =
        [
            "CryBits.Simulation",
            "CryBits.Gameplay.Server",
            "CryBits.Gameplay.Shared",
            "CryBits.Contracts",
        ];
        var failures = new List<string>();

        foreach (var name in projects)
        {
            var assembly = CompiledPath(root, Project(root, name));
            using var module = Mono.Cecil.ModuleDefinition.ReadModule(assembly);

            foreach (var type in AllTypes(module))
            {
                foreach (var field in type.Fields)
                {
                    if (IsFloatingPoint(field.FieldType))
                    {
                        failures.Add($"{name}: {type.FullName}.{field.Name} uses {field.FieldType.FullName}.");
                    }
                }

                foreach (var method in type.Methods)
                {
                    if (IsFloatingPoint(method.ReturnType))
                    {
                        failures.Add($"{name}: {method.FullName} returns {method.ReturnType.FullName}.");
                    }

                    foreach (var parameter in method.Parameters)
                    {
                        if (IsFloatingPoint(parameter.ParameterType))
                        {
                            failures.Add(
                                $"{name}: {method.FullName} parameter '{parameter.Name}' uses {parameter.ParameterType.FullName}."
                            );
                        }
                    }

                    if (!method.HasBody)
                    {
                        continue;
                    }

                    foreach (var variable in method.Body.Variables)
                    {
                        if (IsFloatingPoint(variable.VariableType))
                        {
                            failures.Add(
                                $"{name}: {method.FullName} has local of type {variable.VariableType.FullName}."
                            );
                        }
                    }

                    foreach (var instruction in method.Body.Instructions)
                    {
                        if (
                            instruction.OpCode.Code
                            is Mono.Cecil.Cil.Code.Ldc_R4
                                or Mono.Cecil.Cil.Code.Ldc_R8
                                or Mono.Cecil.Cil.Code.Conv_R4
                                or Mono.Cecil.Cil.Code.Conv_R8
                                or Mono.Cecil.Cil.Code.Conv_R_Un
                        )
                        {
                            failures.Add(
                                $"{name}: {method.FullName} emits floating-point opcode {instruction.OpCode.Code}."
                            );
                        }

                        if (instruction.Operand is Mono.Cecil.TypeReference typeRef)
                        {
                            if (
                                IsFloatingPoint(typeRef) && !IsAllowedFloatingPointTokenCheck(type, method, instruction)
                            )
                            {
                                failures.Add($"{name}: {method.FullName} references {typeRef.FullName}.");
                            }
                            else if (IsForbiddenDeterminismType(typeRef.FullName))
                            {
                                failures.Add($"{name}: {method.FullName} references {typeRef.FullName}.");
                            }
                        }
                        else if (instruction.Operand is Mono.Cecil.MethodReference methodRef)
                        {
                            var declaring = methodRef.DeclaringType?.FullName ?? string.Empty;
                            if (IsForbiddenDeterminismMember(declaring, methodRef.Name))
                            {
                                failures.Add($"{name}: {method.FullName} calls {declaring}.{methodRef.Name}.");
                            }

                            if (
                                (methodRef.DeclaringType is { } decl && IsFloatingPoint(decl))
                                || IsFloatingPoint(methodRef.ReturnType)
                                || methodRef.Parameters.Any(p => IsFloatingPoint(p.ParameterType))
                                || (
                                    methodRef is Mono.Cecil.GenericInstanceMethod genericMethod
                                    && genericMethod.GenericArguments.Any(IsFloatingPoint)
                                )
                            )
                            {
                                failures.Add(
                                    $"{name}: {method.FullName} calls floating-point method {methodRef.FullName}."
                                );
                            }
                        }
                        else if (instruction.Operand is Mono.Cecil.FieldReference fieldRef)
                        {
                            var declaring = fieldRef.DeclaringType?.FullName ?? string.Empty;
                            if (IsForbiddenDeterminismMember(declaring, fieldRef.Name))
                            {
                                failures.Add($"{name}: {method.FullName} accesses {declaring}.{fieldRef.Name}.");
                            }

                            if (
                                (fieldRef.DeclaringType is { } decl && IsFloatingPoint(decl))
                                || IsFloatingPoint(fieldRef.FieldType)
                            )
                            {
                                failures.Add(
                                    $"{name}: {method.FullName} accesses floating-point field {fieldRef.FullName}."
                                );
                            }
                        }
                    }
                }
            }
        }

        var distinct = failures.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        Assert.True(distinct.Length == 0, string.Join(Environment.NewLine, distinct));
    }

    [Fact]
    public void ProductProjects_DoNotReferenceSamples()
    {
        var root = FindRepositoryRoot();
        var failures = new List<string>();

        foreach (var project in Directory.GetFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories))
        {
            var document = XDocument.Load(project);
            foreach (var element in document.Descendants())
            {
                foreach (var attribute in element.Attributes())
                {
                    if (ContainsSamplesPath(attribute.Value))
                    {
                        failures.Add(
                            $"{Path.GetRelativePath(root, project)}: {element.Name.LocalName} {attribute.Name.LocalName}=\"{attribute.Value}\" references samples/."
                        );
                    }
                }

                if (!element.HasElements && ContainsSamplesPath(element.Value))
                {
                    failures.Add(
                        $"{Path.GetRelativePath(root, project)}: <{element.Name.LocalName}>{element.Value}</{element.Name.LocalName}> references samples/."
                    );
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void Content_DoesNotAccessFileSystem()
    {
        var root = FindRepositoryRoot();
        var project = Project(root, "CryBits.Content");
        var failures = new List<string>();

        HashSet<string> forbiddenTypes =
        [
            with(StringComparer.Ordinal),
            "File",
            "Directory",
            "FileStream",
            "FileInfo",
            "DirectoryInfo",
            "FileSystemInfo",
            "DriveInfo",
            "FileSystemWatcher",
            "RandomAccess",
        ];

        using var stream = File.OpenRead(CompiledPath(root, project));
        using var portable = new PEReader(stream);
        var metadata = portable.GetMetadataReader();
        foreach (var handle in metadata.TypeReferences)
        {
            var reference = metadata.GetTypeReference(handle);
            var ns = metadata.GetString(reference.Namespace);
            var name = metadata.GetString(reference.Name);
            if (
                (ns == "System.IO" && forbiddenTypes.Contains(name))
                || ns == "System.IO.Enumeration"
                || ns.StartsWith("System.IO.Enumeration.", StringComparison.Ordinal)
                || ns == "System.IO.MemoryMappedFiles"
                || ns.StartsWith("System.IO.MemoryMappedFiles.", StringComparison.Ordinal)
            )
            {
                failures.Add($"CryBits.Content: compiled assembly must not reference {ns}.{name}.");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void ProductCode_DoesNotUseNullForgivingLiteral()
    {
        var root = FindRepositoryRoot();
        var src = Path.Combine(root, "src");
        var failures = new List<string>();
        var pattern = new Regex(@"\bnull!", RegexOptions.CultureInvariant);

        foreach (var file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (
                relative.Contains("/obj/", StringComparison.Ordinal)
                || relative.Contains("/bin/", StringComparison.Ordinal)
                || relative.Contains("/Migrations/", StringComparison.Ordinal)
            )
            {
                continue;
            }

            var lines = File.ReadAllLines(file);
            for (var index = 0; index < lines.Length; index++)
            {
                var line = lines[index];
                var code = StripTrailingCommentAndStrings(line);
                if (pattern.IsMatch(code))
                {
                    failures.Add($"{relative}:{index + 1}: {line.TrimStart()}");
                }
            }
        }

        Assert.True(
            failures.Count == 0,
            "Product code must not use `null!`; use nullable types, [NotNullWhen], or constructor initialization:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, failures)
        );
    }

    private static string StripTrailingCommentAndStrings(string line)
    {
        var chars = line.ToCharArray();
        var inString = false;
        var escaped = false;
        for (var i = 0; i < chars.Length; i++)
        {
            if (inString)
            {
                var c = chars[i];
                chars[i] = ' ';
                if (escaped)
                {
                    escaped = false;
                }
                else if (c == '\\')
                {
                    escaped = true;
                }
                else if (c == '"')
                {
                    inString = false;
                }
            }
            else if (chars[i] == '"')
            {
                inString = true;
                chars[i] = ' ';
            }
            else if (chars[i] == '/' && i + 1 < chars.Length && chars[i + 1] == '/')
            {
                return new string(chars, 0, i);
            }
        }

        return new string(chars);
    }

    private static bool ContainsSamplesPath(string value)
    {
        var normalized = value.Replace('\\', '/');
        return normalized.Contains("/samples/", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("samples/", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<Mono.Cecil.TypeDefinition> AllTypes(Mono.Cecil.ModuleDefinition module)
    {
        var stack = new Stack<Mono.Cecil.TypeDefinition>(module.Types);
        while (stack.TryPop(out var type))
        {
            yield return type;
            foreach (var nested in type.NestedTypes)
            {
                stack.Push(nested);
            }
        }
    }

    private static bool IsFloatingPoint(Mono.Cecil.TypeReference type)
    {
        if (type.MetadataType is Mono.Cecil.MetadataType.Single or Mono.Cecil.MetadataType.Double)
        {
            return true;
        }

        if (type is Mono.Cecil.GenericInstanceType generic && generic.GenericArguments.Any(IsFloatingPoint))
        {
            return true;
        }

        return type is Mono.Cecil.TypeSpecification spec && IsFloatingPoint(spec.ElementType);
    }

    // TypeShape.Walk checks typeof(float)/typeof(double) via ldtoken specifically to reject them in module contracts.
    private static bool IsAllowedFloatingPointTokenCheck(
        Mono.Cecil.TypeDefinition type,
        Mono.Cecil.MethodDefinition method,
        Mono.Cecil.Cil.Instruction instruction
    ) =>
        instruction.OpCode.Code == Mono.Cecil.Cil.Code.Ldtoken
        && type.FullName == "CryBits.Contracts.Modules.TypeShape"
        && method.Name == "Walk";

    private static bool IsForbiddenDeterminismType(string fullName) =>
        fullName
            is "System.Random"
                or "System.Diagnostics.Stopwatch"
                or "System.Security.Cryptography.RandomNumberGenerator";

    private static bool IsForbiddenDeterminismMember(string declaringType, string memberName) =>
        declaringType switch
        {
            "System.Single" or "System.Double" => true,
            "System.Random" => true,
            "System.Diagnostics.Stopwatch" => true,
            "System.Security.Cryptography.RandomNumberGenerator" => true,
            "System.TimeProvider" => memberName == "get_System",
            "System.DateTime" or "System.DateTimeOffset" => memberName is "get_Now" or "get_UtcNow" or "get_Today",
            "System.Guid" => memberName is "NewGuid" or "CreateVersion7",
            "System.Environment" => memberName is "get_TickCount" or "get_TickCount64",
            _ => false,
        };

    private static readonly string[] PhonePrograms = ["CryBits.Client.Android", "CryBits.Client.iOS"];

    [Fact]
    public void Phone_programs_only_start_the_client()
    {
        var root = FindRepositoryRoot();

        foreach (var name in PhonePrograms)
        {
            var project = Path.Combine(root, "src", name, name + ".csproj");
            Assert.Equal(["CryBits.Client.csproj"], ProjectReferences(project));
        }
    }

    internal static string[] TargetProjects(string root) =>
        [
            .. Directory
                .GetFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories)
                // Phone programs need a mobile workload, so they stay out of the solution (ADR-091).
                .Where(project => !PhonePrograms.Contains(Path.GetFileNameWithoutExtension(project))),
            Path.Combine(root, "tests", "CryBits.Testing", "CryBits.Testing.csproj"),
        ];

    private static string Project(string root, string name) =>
        TargetProjects(root).Single(path => Path.GetFileNameWithoutExtension(path) == name);

    private static string[] CompiledReferences(string root, string project)
    {
        using var stream = File.OpenRead(CompiledPath(root, project));
        using var portable = new PEReader(stream);
        var metadata = portable.GetMetadataReader();
        return
        [
            .. metadata.AssemblyReferences.Select(handle =>
                metadata.GetString(metadata.GetAssemblyReference(handle).Name)
            ),
        ];
    }

    internal static string CompiledPath(string root, string project)
    {
        var name = Path.GetFileNameWithoutExtension(project);
        var assembly = XDocument.Load(project).Descendants("AssemblyName").SingleOrDefault()?.Value ?? name;

        // The tests run from artifacts/bin/<test project>/<configuration>/; every build output is a sibling.
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var bin = Path.Combine(root, "artifacts", "bin", name, output.Name);
        return File.Exists(Path.Combine(bin, assembly + ".dll"))
            ? Path.Combine(bin, assembly + ".dll")
            : Directory
                .GetFiles(Path.Combine(root, "artifacts", "bin", name), assembly + ".dll", SearchOption.AllDirectories)
                .First(file => file.Contains(output.Name, StringComparison.Ordinal));
    }

    private static string[] ProjectReferences(string project) =>
        [
            .. XDocument
                .Load(project)
                .Descendants("ProjectReference")
                .Select(element => element.Attribute("Include")?.Value)
                .Where(value => value is not null)
                .Select(value => Path.GetFileName(value!)),
        ];

    private static string[] PackageReferences(string project) =>
        XDocument
            .Load(project)
            .Descendants("PackageReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(value => value is not null)
            .ToArray()!;

    private static IEnumerable<string> SourceFiles(string project)
    {
        var directory = Path.GetDirectoryName(project)!;

        return Directory
            .EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Where(file =>
                !file.Contains(
                    $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}",
                    StringComparison.Ordinal
                )
                && !file.Contains(
                    $"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}",
                    StringComparison.Ordinal
                )
            );
    }

    internal static string FindRepositoryRoot()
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
