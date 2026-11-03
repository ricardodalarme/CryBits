using CryBits.Client.Composition.Session;
using CryBits.Offline.Host;

namespace CryBits.Client.Host.Tests;

/// <summary>Verifies the online client closure and the offline closure exception.</summary>
public sealed class ClientHostClosureTests
{
    private static readonly string[] ServerLayers =
    [
        "CryBits.Server",
        "CryBits.Server.Composition",
        "CryBits.Server.Host",
        "CryBits.Simulation",
        "CryBits.Persistence",
        "CryBits.Persistence.EntityFrameworkCore",
    ];

    [Fact]
    public void Client_composition_contains_no_server_simulation_or_persistence_assembly()
    {
        var referenced = typeof(LiveClientSession).Assembly
            .GetReferencedAssemblies()
            .Select(assembly => assembly.Name ?? string.Empty)
            .ToArray();

        Assert.DoesNotContain(referenced, name => ServerLayers.Contains(name, StringComparer.Ordinal));
        Assert.DoesNotContain(referenced, name => name.StartsWith("CryBits.Legacy", StringComparison.Ordinal));

        // The composition root reads the immutable simulation contracts for placement and handles, but
        // never the simulation implementation.
        Assert.Contains("CryBits.Simulation.Contracts", referenced);
    }

    [Fact]
    public void Client_host_contains_no_server_simulation_or_persistence_assembly()
    {
        var referenced = typeof(CryBits.Client.Host.ClientHostRuntime).Assembly
            .GetReferencedAssemblies()
            .Select(assembly => assembly.Name ?? string.Empty)
            .ToArray();

        Assert.DoesNotContain(referenced, name => ServerLayers.Contains(name, StringComparer.Ordinal));
        Assert.Contains("CryBits.Client.Runtime", referenced);
        Assert.Contains("CryBits.Client.UI", referenced);
    }

    [Fact]
    public void Offline_host_contains_both_sides_by_design()
    {
        var referenced = typeof(OfflineBootstrapService).Assembly
            .GetReferencedAssemblies()
            .Select(assembly => assembly.Name ?? string.Empty)
            .ToArray();

        Assert.Contains("CryBits.Server", referenced);
        Assert.Contains("CryBits.Server.Composition", referenced);
        Assert.Contains("CryBits.Persistence", referenced);
        Assert.Contains("CryBits.Simulation", referenced);
        Assert.Contains("CryBits.Client.Composition", referenced);
    }
}
