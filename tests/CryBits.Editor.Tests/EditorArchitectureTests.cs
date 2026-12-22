using CryBits.Editors.Services;
using CryBits.Editors.ViewModels;
using Xunit;

namespace CryBits.Editors.Tests;

/// <summary>
/// The editor boundary: no server, protocol, net, simulation, persistence or client runtime.
/// </summary>
public sealed class EditorArchitectureTests
{
    [Fact]
    public void EditorsAssembly_ReferencesNoForbiddenAssembly()
    {
        var assembly = typeof(ShellViewModel).Assembly;
        var references = assembly.GetReferencedAssemblies()
            .Select(static name => name.Name)
            .Where(static name => name is not null)
            .Select(static name => name!)
            .ToHashSet(StringComparer.Ordinal);

        Assert.DoesNotContain("CryBits.Content.Compiler", references);

        string[] forbidden =
        [
            "CryBits.Server",
            "CryBits.Protocol",
            "CryBits.Net",
            "CryBits.Simulation",
            "CryBits.Simulation.Contracts",
            "CryBits.Simulation.Harness",
            "CryBits.Persistence",
            "CryBits.Client.Runtime",
            "CryBits.Client.UI",
        ];

        Assert.All(forbidden, name => Assert.DoesNotContain(name, references));
    }
}
