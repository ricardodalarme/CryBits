using CryBits.Persistence.Models;
using System.Reflection;

namespace CryBits.Persistence.Tests.Repositories;

/// <summary>Verifies the persistence assembly stays free of simulation and network dependencies.</summary>
public sealed class PersistenceAssemblyTests
{
    /// <summary>The durable layer never references the simulation, server, protocol, or transport.</summary>
    [Fact]
    public void Assembly_references_no_upper_layers()
    {
        var references = typeof(AccountRecord).Assembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty)
            .ToArray();

        Assert.DoesNotContain(references, name => name.StartsWith("CryBits.Simulation", StringComparison.Ordinal));
        Assert.DoesNotContain(references, name => name.StartsWith("CryBits.Server", StringComparison.Ordinal));
        Assert.DoesNotContain(references, name => name.StartsWith("CryBits.Net", StringComparison.Ordinal));
        Assert.DoesNotContain(references, name => name.StartsWith("CryBits.Networking", StringComparison.Ordinal));
    }
}
