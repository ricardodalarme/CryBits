using CryBits.Client.Runtime.Events;
using CryBits.Client.Runtime.Replication;
using CryBits.Presentation.Views;
using System.Reflection;

namespace CryBits.Client.Tests.Replication;

/// <summary>
/// Architecture rules for the client packages: presentation is pure view state and the client
/// runtime depends on neither the authoritative simulation nor a legacy stack.
/// </summary>
public sealed class ClientArchitectureTests
{
    private static readonly string[] ForbiddenSourceTokens = ["SFML", "Iguina", "MemoryPack"];

    [Fact]
    public void Presentation_ReferencesAnAllowlistedSetOfCryBitsAssemblies()
    {
        // Allowlist, not a deny list: a new product reference has to be justified here, so the presentation
        // layer cannot silently acquire the protocol, the simulation, the transport, or persistence.
        string[] allowed = ["CryBits.Core", "CryBits.Content"];

        string[] unexpected = ReferencedAssemblyNames(typeof(ReplicaWorld).Assembly)
            .Where(name => name.StartsWith("CryBits.", StringComparison.Ordinal))
            .Where(name => !allowed.Contains(name, StringComparer.Ordinal))
            .ToArray();

        Assert.Empty(unexpected);
    }

    [Fact]
    public void ClientRuntime_DoesNotReferenceTheSimulationOrTheServer()
    {
        string[] referenced = ReferencedAssemblyNames(typeof(ReplicaSynchronizer).Assembly);

        Assert.DoesNotContain("CryBits.Simulation", referenced, StringComparer.Ordinal);
        Assert.DoesNotContain("CryBits.Server", referenced, StringComparer.Ordinal);
        Assert.DoesNotContain("CryBits.Persistence", referenced, StringComparer.Ordinal);
        Assert.DoesNotContain("CryBits.Content.Compiler", referenced, StringComparer.Ordinal);
    }

    [Fact]
    public void ClientEventContract_DoesNotExposeSimulationTypes()
    {
        // The UI and audio layers bind to ClientEvent without referencing CryBits.Simulation.Contracts.
        // A mirrored enum must stay mirrored: a contract type leaking into the payload or a factory
        // parameter would make the stream unusable from a project that only references Client.Runtime.
        var offenders = new List<string>();

        foreach (PropertyInfo property in typeof(ClientEvent).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            AddIfSimulation(property.PropertyType, $"property {property.Name}", offenders);
        }

        foreach (MethodInfo method in typeof(ClientEvent).GetMethods(
            BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            foreach (ParameterInfo parameter in method.GetParameters())
            {
                AddIfSimulation(parameter.ParameterType, $"{method.Name}({parameter.Name})", offenders);
            }
        }

        Assert.Empty(offenders);

        static void AddIfSimulation(Type type, string origin, List<string> failures)
        {
            string? assembly = type.Assembly.GetName().Name;
            if (assembly is not null && assembly.StartsWith("CryBits.Simulation", StringComparison.Ordinal))
            {
                failures.Add($"{origin} exposes {type} from {assembly}.");
            }
        }
    }

    [Fact]
    public void ClientSources_DoNotUseAForbiddenStack()
    {
        string root = FindRepositoryRoot();
        var failures = new List<string>();

        foreach (string project in new[] { "CryBits.Presentation", "CryBits.Client.Runtime" })
        {
            string directory = Path.Combine(root, "src", project);
            foreach (string file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                {
                    continue;
                }

                string text = File.ReadAllText(file);
                foreach (string token in ForbiddenSourceTokens)
                {
                    if (text.Contains(token, StringComparison.Ordinal))
                    {
                        failures.Add($"{Path.GetRelativePath(root, file)}: forbidden token '{token}'.");
                    }
                }
            }
        }

        Assert.Empty(failures);
    }

    [Fact]
    public void ClientSources_DoNotReadTheWallClockOrGenerateIdentities()
    {
        string root = FindRepositoryRoot();
        var failures = new List<string>();

        foreach (string project in new[] { "CryBits.Presentation", "CryBits.Client.Runtime" })
        {
            string directory = Path.Combine(root, "src", project);
            foreach (string file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                {
                    continue;
                }

                string text = File.ReadAllText(file);
                foreach (string token in new[] { "DateTime.UtcNow", "DateTimeOffset.UtcNow", "Guid.NewGuid", "new Random(" })
                {
                    if (text.Contains(token, StringComparison.Ordinal))
                    {
                        failures.Add($"{Path.GetRelativePath(root, file)}: forbidden token '{token}'.");
                    }
                }
            }
        }

        Assert.Empty(failures);
    }

    private static string[] ReferencedAssemblyNames(Assembly assembly)
    {
        return assembly
            .GetReferencedAssemblies()
            .Select(static name => name.Name ?? string.Empty)
            .ToArray();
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

        throw new InvalidOperationException("Could not locate the repository root.");
    }
}
