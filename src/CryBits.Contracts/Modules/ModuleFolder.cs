using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using CryBits.Content.Definitions;

namespace CryBits.Contracts.Modules;

/// <summary>
/// The modules a game brings as assemblies in its <c>modules</c> folder. A program loads them at startup, so
/// a game adds features without building the server or the client itself. Module code runs with full trust,
/// as the program that loads it: only use modules whose source you trust (ADR-074). This includes the editor
/// and <c>crybits build</c> when they open a project that has modules.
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
    /// <exception cref="ModuleException">A module file is not an assembly or could not be loaded.</exception>
    public static IReadOnlyList<Assembly> Load(string gameFolder, params string[] skipReferences) =>
        Load(gameFolder, null, skipReferences);

    /// <summary>
    /// Loads the assemblies of a game's module folder, reporting each assembly skipped as another side's
    /// part.
    /// </summary>
    /// <param name="gameFolder">The game folder.</param>
    /// <param name="skipped">
    /// Receives the file name of every assembly left out because it references one of
    /// <paramref name="skipReferences"/>, or <see langword="null"/> to ignore them.
    /// </param>
    /// <param name="skipReferences">Engine assemblies this program does not have.</param>
    /// <returns>The loaded assemblies; empty when the game has no modules.</returns>
    /// <exception cref="ModuleException">
    /// The modules path is not a readable folder, or a module file is not an assembly or could not be
    /// loaded.
    /// </exception>
    public static IReadOnlyList<Assembly> Load(
        string gameFolder,
        Action<string>? skipped,
        params string[] skipReferences
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(gameFolder);
        ArgumentNullException.ThrowIfNull(skipReferences);
        return LoadFolder(Path.GetFullPath(Path.Combine(gameFolder, Name)), skipped, skipReferences);
    }

    private static List<Assembly> LoadFolder(string folder, Action<string>? skipped, params string[] skipReferences)
    {
        if (File.Exists(folder))
        {
            throw new ModuleException($"The modules path '{folder}' is a file, not a folder.");
        }

        string[] files;
        try
        {
            if (!Directory.Exists(folder))
            {
                return [];
            }

            files = [.. Directory.GetFiles(folder, "*.dll").Order(StringComparer.Ordinal)];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ModuleException($"The modules folder '{folder}' cannot be read: {exception.Message}", exception);
        }

        var loaded = new List<Assembly>();
        foreach (var file in files)
        {
            var fileName = Path.GetFileName(file);
            AssemblyName name;
            string[] references;
            try
            {
                name = AssemblyName.GetAssemblyName(file);
                references = References(file);
            }
            catch (Exception exception)
                when (exception
                        is IOException
                            or UnauthorizedAccessException
                            or BadImageFormatException
                            or ArgumentException
                )
            {
                throw new ModuleException(
                    $"Module '{fileName}' is not a readable assembly: {exception.Message}",
                    exception
                );
            }

            if (references.Any(r => skipReferences.Contains(r, StringComparer.Ordinal)))
            {
                skipped?.Invoke(fileName);
                continue;
            }

            try
            {
                loaded.Add(AssemblyLoadContext.Default.LoadFromAssemblyPath(file));
            }
            catch (Exception exception)
                when (exception
                        is IOException
                            or UnauthorizedAccessException
                            or BadImageFormatException
                            or ArgumentException
                            or TypeLoadException
                )
            {
                throw new ModuleException(
                    $"Module '{name.Name ?? fileName}' ({fileName}) could not be loaded: {exception.Message}",
                    exception
                );
            }
        }

        return loaded;
    }

    /// <summary>
    /// The effect kinds of a game folder: the engine's plus those its shared module parts register. Server
    /// and client parts are left alone, so tools that run neither can read the game's content.
    /// </summary>
    /// <param name="gameFolder">The folder that holds <c>modules</c>.</param>
    /// <param name="builtIn">The shared part of the built-in gameplay, which game modules build on.</param>
    /// <exception cref="ModuleException">A module file or registration is wrong.</exception>
    public static ContentVocabulary LoadEffects(string gameFolder, IGameModule builtIn)
    {
        ArgumentException.ThrowIfNullOrEmpty(gameFolder);
        return LoadEffectsFrom(Path.Combine(gameFolder, Name), builtIn);
    }

    /// <summary>
    /// <see cref="LoadEffects"/> for a folder that holds the module assemblies itself, under any name.
    /// </summary>
    /// <param name="modulesFolder">The folder of module DLLs.</param>
    /// <param name="builtIn">The shared part of the built-in gameplay, which game modules build on.</param>
    /// <exception cref="ModuleException">A module file or registration is wrong.</exception>
    public static ContentVocabulary LoadEffectsFrom(string modulesFolder, IGameModule builtIn) =>
        LoadSharedFrom(modulesFolder, builtIn)?.Effects ?? ContentVocabulary.BuiltIn;

    /// <summary>
    /// The content definition types the game's modules register, in number order.
    /// </summary>
    /// <param name="gameFolder">The folder that holds <c>modules</c>.</param>
    /// <param name="builtIn">The shared part of the built-in gameplay, which game modules build on.</param>
    /// <returns>The definition types; empty when the game has no modules.</returns>
    /// <exception cref="ModuleException">A module file or registration is wrong.</exception>
    public static IReadOnlyList<Type> LoadDefinitionTypes(string gameFolder, IGameModule builtIn)
    {
        ArgumentException.ThrowIfNullOrEmpty(gameFolder);
        return LoadSharedFrom(Path.Combine(gameFolder, Name), builtIn)?.Definitions.Types ?? [];
    }

    /// <summary>
    /// The game the shared module parts in a folder add up to, for tools that run neither server nor client.
    /// </summary>
    /// <param name="modulesFolder">The folder of module DLLs.</param>
    /// <param name="builtIn">The shared part of the built-in gameplay, which game modules build on.</param>
    /// <returns>The game, or <see langword="null"/> when the folder has no module assemblies.</returns>
    /// <exception cref="ModuleException">A module file or registration is wrong.</exception>
    public static GameModel? LoadSharedFrom(string modulesFolder, IGameModule builtIn)
    {
        ArgumentException.ThrowIfNullOrEmpty(modulesFolder);
        ArgumentNullException.ThrowIfNull(builtIn);
        var assemblies = LoadFolder(
            Path.GetFullPath(modulesFolder),
            null,
            "CryBits.Client",
            "CryBits.Rendering",
            "CryBits.Simulation",
            "CryBits.Gameplay.Server",
            "CryBits.Server",
            "CryBits.Persistence"
        );
        if (assemblies.Count == 0)
        {
            return null;
        }

        var builder = new GameBuilder().Add(builtIn);
        foreach (var module in Create<IGameModule>(assemblies))
        {
            builder.Add(module);
        }

        return builder.Build();
    }

    /// <summary>One of each public class that implements <typeparamref name="T"/> and needs no settings.</summary>
    /// <exception cref="ModuleException">A module assembly or type could not be read or created.</exception>
    public static IEnumerable<T> Create<T>(IEnumerable<Assembly> assemblies)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        var created = new List<T>();
        foreach (var assembly in assemblies)
        {
            var module = AssemblyFile(assembly);
            Type[] types;
            try
            {
                types = assembly.GetExportedTypes();
            }
            catch (Exception exception)
                when (exception
                        is ReflectionTypeLoadException
                            or FileNotFoundException
                            or FileLoadException
                            or BadImageFormatException
                            or TypeLoadException
                )
            {
                throw new ModuleException($"Module '{module}' could not be read: {exception.Message}", exception);
            }

            foreach (
                var type in types
                    .Where(t =>
                        t is { IsClass: true, IsAbstract: false }
                        && typeof(T).IsAssignableFrom(t)
                        && t.GetConstructor(Type.EmptyTypes) is not null
                    )
                    .OrderBy(t => t.FullName, StringComparer.Ordinal)
            )
            {
                try
                {
                    created.Add((T)Activator.CreateInstance(type)!);
                }
                catch (Exception exception)
                    when (exception
                            is TargetInvocationException
                                or TypeInitializationException
                                or TypeLoadException
                                or FileNotFoundException
                                or FileLoadException
                                or MissingMethodException
                                or MemberAccessException
                                or ArgumentException
                                or InvalidCastException
                    )
                {
                    var reason = exception;
                    while (
                        reason is TargetInvocationException or TypeInitializationException
                        && reason.InnerException is { } inner
                    )
                    {
                        reason = inner;
                    }

                    throw new ModuleException(
                        $"Module '{module}': {type.FullName} could not be created: {reason.Message}",
                        exception
                    );
                }
            }
        }

        return created;
    }

    private static string[] References(string file)
    {
        using var stream = File.OpenRead(file);
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata)
        {
            throw new BadImageFormatException($"'{file}' has no assembly metadata.");
        }

        var metadata = pe.GetMetadataReader();
        var references = new List<string>();
        foreach (var handle in metadata.AssemblyReferences)
        {
            references.Add(metadata.GetString(metadata.GetAssemblyReference(handle).Name));
        }

        return [.. references];
    }

    private static string AssemblyFile(Assembly assembly)
    {
        var name = assembly.GetName().Name ?? "(unnamed)";
        return string.IsNullOrEmpty(assembly.Location) ? name : $"{name} ({Path.GetFileName(assembly.Location)})";
    }
}
