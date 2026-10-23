using CryBits.Persistence.Models;
using System.Reflection;
using System.Xml.Linq;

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

    private static readonly string[] ForbiddenSourceTokens =
    [
        "DbContext",
        "EntityFrameworkCore",
        "Npgsql",
        "LinqToDB",
        "Microsoft.Data",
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
        Assert.DoesNotContain(references, name => name.StartsWith("CryBits.Legacy", StringComparison.Ordinal));
    }

    /// <summary>The persistence project declares only the Core and Content project references.</summary>
    [Fact]
    public void Project_declares_only_core_and_content_references()
    {
        var root = FindRepositoryRoot();
        var project = XDocument.Load(Path.Combine(root, "src", "CryBits.Persistence", "CryBits.Persistence.csproj"));

        var packageReferences = project.Descendants("PackageReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(value => value is not null)
            .ToArray();
        Assert.Empty(packageReferences);

        var projectReferences = project.Descendants("ProjectReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(value => value is not null)
            .Select(value => Path.GetFileNameWithoutExtension(value!))
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            new[] { "CryBits.Content", "CryBits.Core" },
            projectReferences);
    }

    /// <summary>Persistence sources never import a database provider or ORM type.</summary>
    [Fact]
    public void Sources_contain_no_database_type_tokens()
    {
        var root = FindRepositoryRoot();
        var directory = Path.Combine(root, "src", "CryBits.Persistence");
        var failures = new List<string>();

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
                if (text.Contains(token, StringComparison.Ordinal))
                {
                    failures.Add($"{Path.GetRelativePath(root, file)}: contains '{token}'.");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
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
