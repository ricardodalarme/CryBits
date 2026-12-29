using System.Collections.Immutable;
using CryBits.Content.Catalogs;

namespace CryBits.Content.Pipeline.Folders;

/// <summary>Reads the definition files that modules add, under <c>definitions/&lt;name&gt;/</c>.</summary>
internal static class ModuleDefinitions
{
    /// <summary>The authoring folder that holds module definition folders.</summary>
    internal const string Folder = "definitions";

    /// <summary>One definition record read from a module file.</summary>
    /// <param name="Type">The definition type the module registered.</param>
    /// <param name="Name">The content type name, which is also its folder name.</param>
    /// <param name="File">The path relative to the authoring root.</param>
    /// <param name="Definition">The record.</param>
    internal sealed record DefinitionFile(Type Type, string Name, string File, object Definition);

    /// <summary>The definitions of one module type, in file order.</summary>
    /// <param name="Type">The definition type the module registered.</param>
    /// <param name="Name">The content type name.</param>
    /// <param name="Files">The records read for this type.</param>
    internal sealed record TypeFiles(Type Type, string Name, ImmutableArray<DefinitionFile> Files);

    /// <summary>A file or type that could not be read, with the document it belongs to.</summary>
    /// <param name="Source">The relative file or type path for the diagnostic.</param>
    /// <param name="Message">The problem, including the file path.</param>
    internal sealed record ReadError(string Source, string Message);

    /// <summary>The definitions read and the problems met.</summary>
    /// <param name="Types">The definitions grouped by type, in type name order.</param>
    /// <param name="Errors">The problems, in read order.</param>
    internal sealed record ReadResult(ImmutableArray<TypeFiles> Types, ImmutableArray<ReadError> Errors);

    /// <summary>Reads every module definition file under the given authoring roots.</summary>
    /// <param name="roots">The authoring roots, such as the project and module overlays.</param>
    /// <param name="types">The definition types the game's modules register.</param>
    /// <returns>The definitions per type and every problem met.</returns>
    internal static ReadResult Read(IReadOnlyList<string> roots, IReadOnlyList<Type> types)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(types);

        var errors = ImmutableArray.CreateBuilder<ReadError>();
        var result = ImmutableArray.CreateBuilder<TypeFiles>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (
            var type in types
                .Distinct()
                .OrderBy(static candidate => ContentType.Of(candidate).Name, StringComparer.Ordinal)
        )
        {
            var name = ContentType.Of(type).Name;
            if (!names.Add(name))
            {
                var message = FormattableString.Invariant(
                    $"definitions/{name}: more than one module definition type uses this name."
                );
                errors.Add(new ReadError(FormattableString.Invariant($"definitions/{name}"), message));
                continue;
            }

            var paths = new List<string>();
            foreach (var root in roots)
            {
                var directory = Path.Combine(root, Folder, name);
                try
                {
                    if (Directory.Exists(directory))
                    {
                        paths.AddRange(Directory.GetFiles(directory, "*.json"));
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    var message = FormattableString.Invariant($"definitions/{name}: {exception.Message}");
                    errors.Add(new ReadError(FormattableString.Invariant($"definitions/{name}"), message));
                }
            }

            var files = ImmutableArray.CreateBuilder<DefinitionFile>();
            var ids = new HashSet<Guid>();
            foreach (var path in paths.OrderBy(Path.GetFileName, StringComparer.Ordinal))
            {
                var relative = FormattableString.Invariant($"definitions/{name}/{Path.GetFileName(path)}");
                var fileErrors = new List<string>();
                object? definition;
                try
                {
                    definition = ModuleDefinitionJson.Read(path, relative, type, fileErrors);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    // A module's own record constructor may refuse the values.
                    definition = null;
                    fileErrors.Add($"{relative}: {exception.Message}");
                }

                foreach (var error in fileErrors)
                {
                    errors.Add(new ReadError(relative, error));
                }

                if (definition is null)
                {
                    continue;
                }

                var id = ContentType.Of(definition.GetType()).IdOf(definition);
                if (id == Guid.Empty)
                {
                    errors.Add(new ReadError(relative, $"{relative}: field 'id' is empty. Give it a new UUID."));
                    continue;
                }

                if (!ids.Add(id))
                {
                    errors.Add(
                        new ReadError(
                            relative,
                            $"{relative}: field 'id' repeats the id of another file. Give it a new UUID."
                        )
                    );
                    continue;
                }

                files.Add(new DefinitionFile(type, name, relative, definition));
            }

            result.Add(new TypeFiles(type, name, files.ToImmutable()));
        }

        return new ReadResult(result.ToImmutable(), errors.ToImmutable());
    }
}
