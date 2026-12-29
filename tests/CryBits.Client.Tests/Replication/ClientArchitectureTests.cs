using System.Reflection;
using CryBits.Client.Events;

namespace CryBits.Client.Tests.Replication;

/// <summary>
/// Rules for the client's state code. Which assemblies it may reference is checked by the architecture tests.
/// </summary>
public sealed class ClientArchitectureTests
{
    [Fact]
    public void ClientEventContract_DoesNotExposeSimulationTypes()
    {
        // ClientEvent is the UI and audio boundary. The client shares CryBits.Contracts, so contract enums
        // are expected; simulation types are not, and must never leak into the payload or a factory.
        var offenders = new List<string>();

        foreach (var property in typeof(ClientEvent).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            AddIfSimulation(property.PropertyType, $"property {property.Name}", offenders);
        }

        foreach (
            var method in typeof(ClientEvent).GetMethods(
                BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly
            )
        )
        {
            foreach (var parameter in method.GetParameters())
            {
                AddIfSimulation(parameter.ParameterType, $"{method.Name}({parameter.Name})", offenders);
            }
        }

        Assert.Empty(offenders);

        static void AddIfSimulation(Type type, string origin, List<string> failures)
        {
            var assembly = type.Assembly.GetName().Name;
            if (
                assembly is not null
                && (
                    assembly.StartsWith("CryBits.Simulation", StringComparison.Ordinal)
                    || assembly == "CryBits.Gameplay.Server"
                )
            )
            {
                failures.Add($"{origin} exposes {type} from {assembly}.");
            }
        }
    }

    [Fact]
    public void ClientSources_DoNotReadTheWallClockOrGenerateIdentities()
    {
        var root = FindRepositoryRoot();
        var failures = new List<string>();

        foreach (
            var folder in new[]
            {
                "CryBits.Rendering/DrawLists",
                "CryBits.Rendering/Interpolation",
                "CryBits.Rendering/Views",
                "CryBits.Client/Commands",
                "CryBits.Client/Connection",
                "CryBits.Client/Content",
                "CryBits.Client/Events",
                "CryBits.Client/Prediction",
                "CryBits.Client/Replication",
            }
        )
        {
            var directory = Path.Combine(root, "src", folder);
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
                foreach (
                    var token in new[] { "DateTime.UtcNow", "DateTimeOffset.UtcNow", "Guid.NewGuid", "new Random(" }
                )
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
