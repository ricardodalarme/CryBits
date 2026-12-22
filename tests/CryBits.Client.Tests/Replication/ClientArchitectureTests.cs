using CryBits.Client.Runtime.Events;
using CryBits.Client.Runtime.Replication;
using System.Reflection;

namespace CryBits.Client.Tests.Replication;

/// <summary>
/// Rules for the client's state code. Which assemblies it may reference is checked by the architecture tests.
/// </summary>
public sealed class ClientArchitectureTests
{
    [Fact]
    public void ClientEventContract_DoesNotExposeSimulationTypes()
    {
        // The UI and audio layers bind to ClientEvent without referencing CryBits.Contracts.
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
            if (assembly is not null && (assembly.StartsWith("CryBits.Simulation", StringComparison.Ordinal) || assembly == "CryBits.Contracts"))
            {
                failures.Add($"{origin} exposes {type} from {assembly}.");
            }
        }
    }

    [Fact]
    public void ClientSources_DoNotReadTheWallClockOrGenerateIdentities()
    {
        string root = FindRepositoryRoot();
        var failures = new List<string>();

        foreach (string folder in new[]
        {
            "CryBits.Rendering/Camera", "CryBits.Rendering/Interpolation", "CryBits.Rendering/Views",
            "CryBits.Client/Commands", "CryBits.Client/Connection", "CryBits.Client/Content",
            "CryBits.Client/Diagnostics", "CryBits.Client/Events", "CryBits.Client/Prediction",
            "CryBits.Client/Replication",
        })
        {
            string directory = Path.Combine(root, "src", folder);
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
