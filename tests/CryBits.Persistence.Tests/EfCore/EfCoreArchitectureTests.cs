using System.Reflection;

#pragma warning disable xUnit1051 // These tests use explicit worker lifetimes and bounded waits, not the test token.

namespace CryBits.Persistence.Tests.EfCore;

/// <summary>
/// Architecture rules specific to the persistence provider.
/// </summary>
/// <remarks>
/// EF Core must stay inside the <c>EntityFrameworkCore</c> folder. These tests fail the build if a
/// provider type leaks into the contracts or the store's public surface.
/// </remarks>
public sealed class EfCoreArchitectureTests
{
    private static readonly string[] ForbiddenNamespaces =
    [
        "Microsoft.EntityFrameworkCore",
        "Microsoft.Data.Sqlite",
        "Npgsql",
        "Npgsql.EntityFrameworkCore",
    ];

    [Fact]
    public void Contracts_DoNotUseAProvider()
    {
        var root = FindRepositoryRoot();
        var project = Path.Combine(root, "src", "CryBits.Persistence");

        var leaked = Directory
            .EnumerateFiles(project, "*.cs", SearchOption.AllDirectories)
            .Where(file =>
                !Path.GetRelativePath(project, file).StartsWith("EntityFrameworkCore", StringComparison.Ordinal)
            )
            .Where(file =>
                ForbiddenNamespaces.Any(ns => File.ReadAllText(file).Contains($"using {ns}", StringComparison.Ordinal))
            )
            .ToArray();

        Assert.Empty(leaked);
    }

    [Fact]
    public void PersistenceAssembly_DoesNotExposeProviderTypes()
    {
        var assembly = Assembly.Load("CryBits.Persistence");
        var leaks = new List<string>();

        foreach (
            var type in assembly
                .GetExportedTypes()
                .Where(static type =>
                    type.Namespace?.StartsWith("CryBits.Persistence.EntityFrameworkCore", StringComparison.Ordinal)
                    != true
                )
        )
        {
            leaks.AddRange(ProviderTypesIn($"type {type.FullName}", type));
            foreach (var member in type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
            {
                leaks.AddRange(MemberProviderTypes(type, member));
            }
        }

        Assert.True(leaks.Count == 0, string.Join(Environment.NewLine, leaks));
    }

    [Fact]
    public void StorePublicSurface_DoesNotExposeProviderTypes()
    {
        var assembly = Assembly.Load("CryBits.Persistence");
        var store = assembly.GetType("CryBits.Persistence.EntityFrameworkCore.EfPersistenceStore");
        Assert.NotNull(store);

        var leaks = new List<string>();
        foreach (
            var member in store.GetMembers(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly
            )
        )
        {
            leaks.AddRange(MemberProviderTypes(store, member));
        }

        Assert.True(leaks.Count == 0, string.Join(Environment.NewLine, leaks));
    }

    [Fact]
    public void ProviderAssembly_IsTheOnlyEfCoreBoundary()
    {
        var provider = Assembly.Load("CryBits.Persistence");
        var referenced = provider.GetReferencedAssemblies().Select(reference => reference.Name).ToArray();

        Assert.Contains("CryBits.Core", referenced);
        Assert.Contains("CryBits.Content", referenced);
        Assert.DoesNotContain("CryBits.Simulation", referenced);
        Assert.DoesNotContain("CryBits.Networking", referenced);
        Assert.DoesNotContain("CryBits.Networking", referenced);
    }

    private static IEnumerable<string> MemberProviderTypes(Type declaringType, MemberInfo member)
    {
        var type = member switch
        {
            PropertyInfo property => property.PropertyType,
            MethodInfo method => method.ReturnType,
            FieldInfo field => field.FieldType,
            ConstructorInfo constructor => constructor.DeclaringType,
            _ => null,
        };

        return type is null ? [] : ProviderTypesIn($"{declaringType.FullName}.{member.Name}", type);
    }

    private static IEnumerable<string> ProviderTypesIn(string label, Type type)
    {
        foreach (var candidate in Expand(type))
        {
            if (
                candidate.Namespace is not null
                && ForbiddenNamespaces.Any(ns => candidate.Namespace.StartsWith(ns, StringComparison.Ordinal))
            )
            {
                yield return $"{label}: exposes {candidate.FullName}.";
            }
        }
    }

    private static IEnumerable<Type> Expand(Type type)
    {
        yield return type;

        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments())
            {
                foreach (var nested in Expand(argument))
                {
                    yield return nested;
                }
            }
        }

        if (type.HasElementType && type.GetElementType() is { } element)
        {
            foreach (var nested in Expand(element))
            {
                yield return nested;
            }
        }
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CryBits.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Could not locate the repository root.");
    }
}
