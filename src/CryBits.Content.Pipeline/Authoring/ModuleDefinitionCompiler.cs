using System.Collections.Immutable;
using System.Text;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Pipeline.Folders;

namespace CryBits.Content.Pipeline.Authoring;

/// <summary>Reads and checks the definitions modules add, and keeps them for the bundle.</summary>
internal static class ModuleDefinitionCompiler
{
    private const string Folder = "definitions";

    /// <summary>
    /// The snapshot with the module documents and, so references between them resolve, their catalogs.
    /// </summary>
    internal static ContentSnapshot Compile(
        IReadOnlyList<string> roots,
        IReadOnlyList<Type> types,
        ContentSnapshot snapshot,
        CompileDiagnosticBag diagnostics
    )
    {
        var byName = types.Distinct().ToDictionary(type => ContentType.Of(type).Name, StringComparer.Ordinal);
        RefuseUnknownFolders(roots, byName.Keys, diagnostics);
        if (byName.Count == 0)
        {
            return snapshot;
        }

        var definitions = snapshot.Definitions;
        var documents = ImmutableArray.CreateBuilder<ModuleDefinitionDocument>();
        var loaded = new List<(string File, object Definition)>();
        foreach (var (name, type) in byName.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            var items = new List<object>();
            var ids = new HashSet<Guid>();
            var files = roots
                .Select(root => Path.Combine(root, Folder, name))
                .Where(Directory.Exists)
                .SelectMany(static directory => Directory.GetFiles(directory, "*.json"))
                .OrderBy(static file => Path.GetFileName(file), StringComparer.Ordinal);
            foreach (var path in files)
            {
                var file = $"{Folder}/{name}/{Path.GetFileName(path)}";
                var errors = new List<string>();
                object? definition;
                try
                {
                    definition = ModuleDefinitionJson.Read(path, file, type, errors);
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    // A module's own record constructor may refuse the values.
                    definition = null;
                    errors.Add($"{file}: {exception.Message}");
                }

                if (definition is not null)
                {
                    var id = ContentType.Of(definition.GetType()).IdOf(definition);
                    if (id == Guid.Empty)
                    {
                        errors.Add($"{file}: field 'id' is empty. Give it a new UUID.");
                    }
                    else if (!ids.Add(id))
                    {
                        errors.Add($"{file}: field 'id' repeats the id of another file. Give it a new UUID.");
                    }
                    else
                    {
                        items.Add(definition);
                        loaded.Add((file, definition));
                        var json = ModuleDefinitionJson.ToJsonObject(definition).ToJsonString();
                        documents.Add(new ModuleDefinitionDocument(name, file, [.. Encoding.UTF8.GetBytes(json)]));
                    }
                }

                foreach (var error in errors)
                {
                    Report(diagnostics, file, error);
                }
            }

            definitions = definitions.WithCatalog(ContentType.Of(type).CreateCatalog(items));
        }

        foreach (var (file, definition) in loaded)
        {
            foreach (var problem in ModuleReferences.Problems(definition))
            {
                Report(diagnostics, file, $"{file}: {problem}");
            }

            foreach (var missing in ModuleReferences.FindMissing(definition, definitions))
            {
                Report(
                    diagnostics,
                    file,
                    $"{file}: field '{missing.Field}' refers to {missing.Target.Name} {missing.Id}, which does not exist."
                );
            }
        }

        return snapshot.WithDefinitions(definitions with { ModuleDocuments = documents.ToImmutable() });
    }

    private static void RefuseUnknownFolders(
        IReadOnlyList<string> roots,
        IEnumerable<string> known,
        CompileDiagnosticBag diagnostics
    )
    {
        var names = known.ToHashSet(StringComparer.Ordinal);
        foreach (
            var directory in roots
                .Select(static root => Path.Combine(root, Folder))
                .Where(Directory.Exists)
                .SelectMany(Directory.GetDirectories)
                .Order(StringComparer.Ordinal)
        )
        {
            var name = Path.GetFileName(directory);
            if (!names.Contains(name) && Directory.EnumerateFiles(directory, "*.json").Any())
            {
                diagnostics.Error(
                    CompileDiagnosticCodes.UnknownDefinitionFolder,
                    $"{Folder}/{name}: no module of this game defines '{name}', so its files would not be in the game.",
                    CompileSources.Document($"{Folder}/{name}"),
                    "Add the module that defines it to the modules folder, or correct the folder name."
                );
            }
        }
    }

    private static void Report(CompileDiagnosticBag diagnostics, string file, string message) =>
        diagnostics.Error(
            CompileDiagnosticCodes.InvalidModuleDefinition,
            message,
            CompileSources.Document(file),
            "Correct the file."
        );
}
