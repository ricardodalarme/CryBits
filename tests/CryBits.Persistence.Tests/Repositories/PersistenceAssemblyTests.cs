using CryBits.Persistence.Models;
using System.Reflection;

namespace CryBits.Persistence.Tests.Repositories;

/// <summary>Verifies the persistence assembly stays free of database and simulation dependencies.</summary>
public sealed class PersistenceAssemblyTests
{
    private static readonly string[] ForbiddenReferenceFragments =
    [
        "EntityFrameworkCore",
        "Microsoft.Data",
        "Npgsql",
        "Sqlite",
        "LinqToDB",
        "Dapper",
    ];

    /// <summary>The compiled assembly references no database provider or ORM.</summary>
    [Fact]
    public void Assembly_references_no_database_types()
    {
        var references = typeof(AccountRecord).Assembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty)
            .ToArray();

        foreach (var reference in references)
        {
            Assert.DoesNotContain(
                ForbiddenReferenceFragments,
                fragment => reference.Contains(fragment, StringComparison.OrdinalIgnoreCase));
        }
    }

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
        Assert.DoesNotContain(references, name => name.StartsWith("CryBits.Protocol", StringComparison.Ordinal));
    }
}
