using System.Reflection;
using System.Runtime.Loader;

namespace CryBits.Contracts.Modules;

/// <summary>
/// The modules a game brings as assemblies in its <c>modules</c> folder. A program loads them at startup, so
/// a game adds features without building the server or the client itself.
/// </summary>
public static class ModuleFolder
{
    /// <summary>The folder name inside a game folder.</summary>
    public const string Name = "modules";

    /// <summary>Loads the assemblies of a game's module folder, in file name order.</summary>
    /// <param name="gameFolder">The game folder.</param>
    /// <param name="skipReferences">
    /// Engine assemblies this program does not have, such as the client's on a server. An assembly that
    /// references one is the other side's part and is left alone.
    /// </param>
    /// <returns>The loaded assemblies; empty when the game has no modules.</returns>
    public static IReadOnlyList<Assembly> Load(string gameFolder, params string[] skipReferences)
    {
        ArgumentException.ThrowIfNullOrEmpty(gameFolder);
        var folder = Path.GetFullPath(Path.Combine(gameFolder, Name));
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var loaded = new List<Assembly>();
        foreach (var file in Directory.GetFiles(folder, "*.dll").Order(StringComparer.Ordinal))
        {
            var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(file);
            if (!assembly.GetReferencedAssemblies().Any(r => skipReferences.Contains(r.Name)))
            {
                loaded.Add(assembly);
            }
        }

        return loaded;
    }

    /// <summary>One of each public class that implements <typeparamref name="T"/> and needs no settings.</summary>
    public static IEnumerable<T> Create<T>(IEnumerable<Assembly> assemblies)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        return assemblies
            .SelectMany(a => a.GetExportedTypes())
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(T).IsAssignableFrom(t)
                && t.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .Select(t => (T)Activator.CreateInstance(t)!);
    }
}
