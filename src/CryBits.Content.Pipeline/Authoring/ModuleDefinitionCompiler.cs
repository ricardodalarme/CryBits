using System.Collections.Immutable;
using System.Text;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Pipeline.Folders;

namespace CryBits.Content.Pipeline.Authoring;

/// <summary>Reads and checks the definitions modules add, and keeps them for the bundle.</summary>
internal static class ModuleDefinitionCompiler
{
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

        var read = ModuleDefinitions.Read(roots, types);
        foreach (var error in read.Errors)
        {
            Report(diagnostics, error.Source, error.Message);
        }

        var definitions = snapshot.Definitions;
        var documents = ImmutableArray.CreateBuilder<ModuleDefinitionDocument>();
        var loaded = new List<(string File, object Definition)>();
        foreach (var typeFiles in read.Types)
        {
            var items = new List<object>();
            foreach (var file in typeFiles.Files)
            {
                items.Add(file.Definition);
                loaded.Add((file.File, file.Definition));
                var json = ModuleDefinitionJson.ToJsonObject(file.Definition).ToJsonString();
                documents.Add(
                    new ModuleDefinitionDocument(typeFiles.Name, file.File, [.. Encoding.UTF8.GetBytes(json)])
                );
            }

            definitions = definitions.WithCatalog(ContentType.Of(typeFiles.Type).CreateCatalog(items));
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
        var names = known
            .Concat(ContentType.BuiltIn.Select(static type => type.ListName))
            .ToHashSet(StringComparer.Ordinal);
        foreach (
            var directory in roots
                .Select(static root => Path.Combine(root, ModuleDefinitions.Folder))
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
                    $"{ModuleDefinitions.Folder}/{name}: no module of this game defines '{name}', so its files would not be in the game.",
                    CompileSources.Document($"{ModuleDefinitions.Folder}/{name}"),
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
