using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Content.Reading;
using CryBits.Content.Rules;
using CryBits.Core.Diagnostics;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using SkiaSharp;

namespace CryBits.Content.Pipeline.Folders;

/// <summary>
/// A game kept as a folder of JSON files and assets, opened for editing.
/// </summary>
/// <remarks>
/// The folder has the layout the content compiler reads: <c>rules.json</c>, <c>assets.json</c>,
/// <c>definitions/</c>, <c>maps/</c>, <c>localization/</c>, <c>ui/</c> and <c>assets/</c>. A save writes
/// only what changed since the folder was opened, so a Git diff shows the edit and nothing else.
/// Nothing is read, written or deleted through a symbolic link that leads outside the folder.
/// </remarks>
public sealed class ProjectFolder
{
    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly JsonDocumentOptions Lenient = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Dictionary<string, ContentHash> _seen;

    // Which file each module definition was read from. Saving never guesses again.
    private readonly Dictionary<(Type Type, Guid Id), string> _moduleFiles;

    private ProjectFolder(
        string path,
        ContentSnapshot snapshot,
        Dictionary<string, ContentHash> seen,
        ContentVocabulary effects,
        Dictionary<(Type Type, Guid Id), string> moduleFiles
    )
    {
        _moduleFiles = moduleFiles;
        Path = path;
        Snapshot = snapshot;
        _seen = seen;
        Effects = effects;
    }

    /// <summary>The absolute folder path.</summary>
    public string Path { get; }

    /// <summary>The content as last opened or saved.</summary>
    public ContentSnapshot Snapshot { get; private set; }

    /// <summary>The effect registry used to compile, read, validate, and write this project.</summary>
    public ContentVocabulary Effects { get; }

    /// <summary>Opens a project folder.</summary>
    /// <param name="path">The project folder path.</param>
    /// <exception cref="ProjectFolderException">The folder has problems that stop it from loading.</exception>
    public static ProjectFolder Open(string path) => Open(path, null);

    /// <summary>Opens a project folder with an effect registry.</summary>
    /// <param name="path">The project folder path.</param>
    /// <param name="effects">The effect registry that recognizes custom effects, or <see langword="null"/> for built-ins.</param>
    /// <exception cref="ProjectFolderException">The folder has problems that stop it from loading.</exception>
    public static ProjectFolder Open(string path, ContentVocabulary? effects) => Open(path, effects, null);

    /// <summary>Opens a project folder with an effect registry and the definition types its modules add.</summary>
    /// <param name="path">The project folder path.</param>
    /// <param name="effects">The effect registry that recognizes custom effects, or <see langword="null"/> for built-ins.</param>
    /// <param name="moduleDefinitionTypes">
    /// The definition types the game's modules register, or <see langword="null"/> for none.
    /// </param>
    /// <exception cref="ProjectFolderException">The folder has problems that stop it from loading.</exception>
    public static ProjectFolder Open(
        string path,
        ContentVocabulary? effects,
        IReadOnlyList<Type>? moduleDefinitionTypes
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var registry = effects ?? ContentVocabulary.BuiltIn;
        var root = System.IO.Path.GetFullPath(path);
        if (!File.Exists(System.IO.Path.Combine(root, "rules.json")))
        {
            throw new ProjectFolderException($"'{root}' is not a CryBits project: it has no rules.json.");
        }

        try
        {
            ContentPaths.RequireLinksInside(root);
        }
        catch (Exception exception)
            when (exception is ContentToolException or IOException or UnauthorizedAccessException)
        {
            throw new ProjectFolderException(exception.Message, exception);
        }

        // Fingerprint first: a file changed while compiling is then reported at save instead of missed.
        var seen = Fingerprint(root);
        var output = System.IO.Path.GetTempFileName();
        try
        {
            var result = ContentCompiler.Compile(
                new ContentCompileRequest(
                    root,
                    System.IO.Path.Combine(root, "assets"),
                    ContentRevision.New(),
                    ContentSchemaVersion.Current,
                    Strict: false,
                    output,
                    registry
                )
            );
            if (!result.Success)
            {
                var problems = result
                    .Diagnostics.Where(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                    .Select(static diagnostic => $"{diagnostic.Source}: {diagnostic.Message}");
                throw new ProjectFolderException(
                    $"The project has problems:{Environment.NewLine}{string.Join(Environment.NewLine, problems)}"
                );
            }

            var read = ContentBundleSnapshotReader.Read(
                File.ReadAllBytes(output),
                result.SchemaHash,
                effects: registry
            );
            if (!read.Success)
            {
                throw new ProjectFolderException(read.Error!.Value.Message);
            }

            var snapshot = read.Snapshot!;
            var moduleFiles = new Dictionary<(Type Type, Guid Id), string>();
            if (moduleDefinitionTypes is { Count: > 0 })
            {
                snapshot = LoadModuleDefinitions(root, snapshot, moduleDefinitionTypes, moduleFiles);
            }

            return new ProjectFolder(root, snapshot, seen, registry, moduleFiles);
        }
        finally
        {
            File.Delete(output);
        }
    }

    /// <summary>Writes a minimal project with no definitions or maps into a new or empty folder and opens it.</summary>
    /// <param name="path">The project folder path.</param>
    /// <exception cref="ProjectFolderException">The folder already has files in it.</exception>
    public static ProjectFolder CreateEmpty(string path) => CreateEmpty(path, null);

    /// <summary>Writes a minimal project with no definitions or maps and opens it with an effect registry.</summary>
    /// <param name="path">The project folder path.</param>
    /// <param name="effects">The effect registry that recognizes custom effects, or <see langword="null"/> for built-ins.</param>
    /// <exception cref="ProjectFolderException">The folder already has files in it.</exception>
    public static ProjectFolder CreateEmpty(string path, ContentVocabulary? effects)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var root = System.IO.Path.GetFullPath(path);
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
        {
            throw new ProjectFolderException($"'{root}' is not empty. Pick a new or empty folder.");
        }

        ProjectTemplate.WriteEmpty(root);
        return Open(root, effects);
    }

    /// <summary>Writes a starter game into a new or empty folder and opens it.</summary>
    /// <param name="path">The project folder path.</param>
    /// <exception cref="ProjectFolderException">The folder already has files in it.</exception>
    public static ProjectFolder Create(string path) => Create(path, null);

    /// <summary>Writes a starter game into a new or empty folder and opens it with an effect registry.</summary>
    /// <param name="path">The project folder path.</param>
    /// <param name="effects">The effect registry that recognizes custom effects, or <see langword="null"/> for built-ins.</param>
    /// <exception cref="ProjectFolderException">The folder already has files in it.</exception>
    public static ProjectFolder Create(string path, ContentVocabulary? effects)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var root = System.IO.Path.GetFullPath(path);
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
        {
            throw new ProjectFolderException($"'{root}' is not empty. Pick a new or empty folder.");
        }

        ProjectTemplate.Write(root);
        return Open(root, effects);
    }

    /// <summary>Saves a draft of <see cref="Snapshot"/>.</summary>
    /// <param name="draft">The edited content.</param>
    /// <param name="overwriteExternalChanges">
    /// Apply the edit even to files another program changed. Their other values are kept.
    /// </param>
    /// <returns>The files written or deleted, relative to the folder.</returns>
    /// <exception cref="ProjectFolderChangedException">A file changed outside the editor.</exception>
    /// <exception cref="ProjectFolderException">The draft holds a change that cannot be saved yet.</exception>
    public IReadOnlyList<string> Save(ContentSnapshot draft, bool overwriteExternalChanges = false)
    {
        ArgumentNullException.ThrowIfNull(draft);
        RejectUnsupported(draft);

        var documents = new Dictionary<string, Document>(StringComparer.Ordinal);
        var removedModuleFiles = new HashSet<string>(StringComparer.Ordinal);
        SaveDefinitions(draft, documents);
        var created = new Dictionary<(Type Type, Guid Id), string>();
        SaveModuleDefinitions(draft, documents, removedModuleFiles, created);
        SaveLocalization(draft.Localization, documents);
        SaveRules(draft.Rules, documents);
        SaveAssets(draft.Assets, documents);
        var maps = ChangedMaps(draft.Maps);

        var changed = documents
            .Keys.Concat(maps.Keys)
            .Concat(removedModuleFiles)
            // Removing a file that is already gone changes nothing, so it is no conflict.
            .Where(file => !Matches(file) && !(removedModuleFiles.Contains(file) && !File.Exists(Full(file))))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (changed.Length > 0 && !overwriteExternalChanges)
        {
            throw new ProjectFolderChangedException(changed);
        }

        foreach (var file in documents.Keys.Order(StringComparer.Ordinal))
        {
            var document = documents[file];
            var target = Full(file);
            if (document.IsEmpty)
            {
                File.Delete(target);
                _seen.Remove(file);
                continue;
            }

            var bytes = document.Render();
            Write(target, bytes);
            _seen[file] = ContentHash.From(bytes);
        }

        foreach (var file in maps.Keys.Order(StringComparer.Ordinal))
        {
            var bytes = maps[file];
            if (bytes is null)
            {
                File.Delete(Full(file));
                _seen.Remove(file);
                continue;
            }

            Write(Full(file), bytes);
            _seen[file] = ContentHash.From(bytes);
        }

        foreach (var file in removedModuleFiles.Order(StringComparer.Ordinal))
        {
            var target = Full(file);
            if (File.Exists(target))
            {
                File.Delete(target);
            }

            _seen.Remove(file);
        }

        foreach (
            var key in _moduleFiles
                .Where(pair => removedModuleFiles.Contains(pair.Value))
                .Select(pair => pair.Key)
                .ToArray()
        )
        {
            _moduleFiles.Remove(key);
        }

        foreach (var (key, file) in created)
        {
            _moduleFiles[key] = file;
        }

        Snapshot = draft;
        return [.. documents.Keys.Concat(maps.Keys).Concat(removedModuleFiles).Order(StringComparer.Ordinal)];
    }

    private static ContentSnapshot LoadModuleDefinitions(
        string root,
        ContentSnapshot snapshot,
        IReadOnlyList<Type> moduleDefinitionTypes,
        Dictionary<(Type Type, Guid Id), string> moduleFiles
    )
    {
        var errors = new List<string>();
        var definitions = snapshot.Definitions;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (
            var type in moduleDefinitionTypes
                .Distinct()
                .OrderBy(static candidate => candidate.FullName, StringComparer.Ordinal)
        )
        {
            var name = ContentType.Of(type).Name;
            if (!names.Add(name))
            {
                errors.Add(
                    FormattableString.Invariant(
                        $"definitions/{name}: more than one module definition type uses this name."
                    )
                );
                continue;
            }

            var items = new List<object>();
            var ids = new HashSet<Guid>();
            var directory = System.IO.Path.Combine(root, "definitions", name);
            string[] files;
            try
            {
                files = Directory.Exists(directory)
                    ? [.. Directory.GetFiles(directory, "*.json").Order(StringComparer.Ordinal)]
                    : [];
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                errors.Add($"definitions/{name}: {exception.Message}");
                continue;
            }

            foreach (var file in files)
            {
                var relative = $"definitions/{name}/{System.IO.Path.GetFileName(file)}";
                var definition = ModuleDefinitionJson.Read(file, relative, type, errors);
                if (definition is null)
                {
                    continue;
                }

                var id = ContentType.Of(definition.GetType()).IdOf(definition);
                if (id == Guid.Empty)
                {
                    errors.Add($"{relative}: field 'id' is empty. Give it a new UUID.");
                    continue;
                }

                if (!ids.Add(id))
                {
                    errors.Add($"{relative}: field 'id' repeats the id of another file. Give it a new UUID.");
                    continue;
                }

                moduleFiles[(type, id)] = relative;
                items.Add(definition);
            }

            definitions = definitions.WithCatalog(ContentType.Of(type).CreateCatalog(items));
        }

        if (errors.Count > 0)
        {
            throw new ProjectFolderException(
                $"The module definitions have problems:{Environment.NewLine}{string.Join(Environment.NewLine, errors)}"
            );
        }

        return snapshot.WithDefinitions(definitions);
    }

    private void SaveModuleDefinitions(
        ContentSnapshot draft,
        Dictionary<string, Document> documents,
        HashSet<string> removed,
        Dictionary<(Type Type, Guid Id), string> createdFiles
    )
    {
        var types = new HashSet<Type>(
            Snapshot.Definitions.ModuleCatalogs.Select(static catalog => catalog.DefinitionType)
        );
        foreach (var catalog in draft.Definitions.ModuleCatalogs)
        {
            types.Add(catalog.DefinitionType);
        }

        foreach (var type in types.OrderBy(static candidate => candidate.FullName, StringComparer.Ordinal))
        {
            var name = ContentType.Of(type).Name;
            var before = DefinitionsById(Snapshot.Definitions.Find(type));
            var after = DefinitionsById(draft.Definitions.Find(type));
            if (before.Count == 0 && after.Count == 0)
            {
                continue;
            }

            foreach (var id in before.Keys.Where(id => !after.ContainsKey(id)))
            {
                if (ModuleFile(type, id) is { } file)
                {
                    removed.Add(file);
                }
            }

            foreach (var (id, definition) in after.OrderBy(static pair => pair.Key))
            {
                before.TryGetValue(id, out var previous);
                var afterJson = ModuleDefinitionJson.ToJsonObject(definition);
                var beforeJson = previous is null ? [] : ModuleDefinitionJson.ToJsonObject(previous);
                if (previous is not null && JsonNode.DeepEquals(beforeJson, afterJson))
                {
                    continue;
                }

                var file = ModuleFile(type, id);
                if (file is not null && File.Exists(Full(file)))
                {
                    var document = Load(documents, file);
                    document.IgnoreNameCase = true;
                    document.Merge(beforeJson, afterJson, document.Root, []);
                    continue;
                }

                var created = file ?? NewModuleFile(name, id, documents, removed);
                var newDocument = new Document(null, []);
                newDocument.Merge([], afterJson, newDocument.Root, []);
                documents[created] = newDocument;
                createdFiles[(type, id)] = created;
            }
        }
    }

    private static Dictionary<Guid, object> DefinitionsById(IDefinitionCatalog? catalog)
    {
        var definitions = new Dictionary<Guid, object>();
        if (catalog is null)
        {
            return definitions;
        }

        foreach (var definition in catalog.Definitions)
        {
            definitions[ContentType.Of(definition.GetType()).IdOf(definition)] = definition;
        }

        return definitions;
    }

    /// <summary>
    /// The file a module definition was read from, following a rename made outside the editor. A file
    /// deleted outside keeps its old name, so an edit writes it again and a removal has nothing to do.
    /// </summary>
    private string? ModuleFile(Type type, Guid id)
    {
        if (!_moduleFiles.TryGetValue((type, id), out var file) || File.Exists(Full(file)))
        {
            return file;
        }

        // Writing a second file with the same id would stop the project from opening.
        if (Files($"definitions/{ContentType.Of(type).Name}").FirstOrDefault(found => Holds(found, id)) is { } renamed)
        {
            _moduleFiles[(type, id)] = renamed;
            return renamed;
        }

        return file;
    }

    private bool Holds(string file, Guid id)
    {
        try
        {
            return Parse(file)
                .Any(property =>
                    string.Equals(property.Key, "id", StringComparison.OrdinalIgnoreCase)
                    && property.Value is JsonValue value
                    && value.TryGetValue(out string? text)
                    && Guid.TryParse(text, out var found)
                    && found == id
                );
        }
        catch (ProjectFolderException)
        {
            return false;
        }
    }

    private string NewModuleFile(string name, Guid id, Dictionary<string, Document> documents, HashSet<string> removed)
    {
        var stem = FormattableString.Invariant($"definitions/{name}/{id:N}");
        var file = stem + ".json";
        for (var suffix = 2; File.Exists(Full(file)) || documents.ContainsKey(file) || removed.Contains(file); suffix++)
        {
            file = FormattableString.Invariant($"{stem}-{suffix}.json");
        }

        return file;
    }

    /// <summary>
    /// Copies an image or sound into <c>assets/</c> and lists it in <c>assets.json</c>. The file is written
    /// at once, without waiting for a save.
    /// </summary>
    /// <returns>The assets of the game, the new one included.</returns>
    /// <exception cref="ProjectFolderException">
    /// The file is not a kind the game can use, or <c>assets.json</c> changed outside the editor. The folder
    /// is left as it was.
    /// </exception>
    public AssetCatalog Import(string source, AssetUse use)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        var extension = System.IO.Path.GetExtension(source).ToLowerInvariant();
        var audio = use is AssetUse.Sound or AssetUse.Music;
        if (audio ? extension is not (".wav" or ".ogg") : extension is not (".png" or ".jpg" or ".jpeg"))
        {
            throw new ProjectFolderException(
                audio ? "A sound must be a .wav or .ogg file." : "An image must be a .png or .jpg file."
            );
        }

        var (directory, kind) = use switch
        {
            AssetUse.Character => ("sprites", "spriteSheet"),
            AssetUse.Icon => ("icons", "texture"),
            AssetUse.Sound => ("sounds", "sound"),
            AssetUse.Music => ("music", "music"),
            _ => ("textures", "texture"),
        };
        var entry = new JsonObject { ["kind"] = kind };
        var name = System.IO.Path.GetFileNameWithoutExtension(source);
        if (use == AssetUse.Character)
        {
            CutCharacter(source, name, entry);
        }

        var path = $"{directory}/{name}{extension}";
        for (var number = 2; File.Exists(Full($"assets/{path}")); number++)
        {
            path = $"{directory}/{name}-{number}{extension}";
        }

        var content = File.ReadAllBytes(source);
        var id = StableContentIds.Derive(
            FormattableString.Invariant($"asset:{path}:{ContentHash.From(content).ToHex()}")
        );
        return AddAsset(id, path, entry, content);
    }

    /// <summary>
    /// Puts single pictures together into one character sheet, cut and with its animations, and adds it
    /// like an import.
    /// </summary>
    /// <returns>The assets of the game and what was made up for pictures that were not given.</returns>
    /// <exception cref="ProjectFolderException">The pictures cannot make a sheet.</exception>
    public (AssetCatalog Assets, AssetId Sheet, IReadOnlyList<string> Notes) ImportPictures(IReadOnlyList<string> files)
    {
        var sheet = PictureSheet.Build(files);
        var path = $"sprites/{sheet.Name}.png";
        for (var number = 2; File.Exists(Full($"assets/{path}")); number++)
        {
            path = $"sprites/{sheet.Name}-{number}.png";
        }

        var id = StableContentIds.Derive(
            FormattableString.Invariant($"asset:{path}:{ContentHash.From(sheet.Png.AsSpan()).ToHex()}")
        );
        var frame = sheet.Cut.Frames[0];
        var (pivotX, pivotY) = SheetPatterns.Pivot(frame.Width, frame.Height, Snapshot.Rules.TileSize);
        var entry = new JsonObject { ["kind"] = "spriteSheet" };
        var asset = new AssetDescriptor(
            new AssetId(id),
            AssetKind.SpriteSheet,
            ContentHash.From(sheet.Png.AsSpan()),
            sheet.Width,
            sheet.Height,
            pivotX,
            pivotY,
            0,
            sheet.Cut.Frames,
            sheet.Cut.Sheet
        );
        foreach (var (key, value) in SheetJson(asset))
        {
            entry[key] = value!.DeepClone();
        }

        return (AddAsset(id, path, entry, [.. sheet.Png]), new AssetId(id), sheet.Notes);
    }

    /// <summary>
    /// Adds the transparent image that unpainted map cells show, unless the game has it. Like an import,
    /// it is written at once.
    /// </summary>
    /// <returns>The assets of the game.</returns>
    public AssetCatalog EnsureBlankTile()
    {
        if (Snapshot.Assets.TryGet(BlankTileAsset.Id, out _))
        {
            return Snapshot.Assets;
        }

        return AddAsset(
            BlankTileAsset.Id.Value,
            BlankTileAsset.Path,
            new JsonObject { ["kind"] = "texture" },
            BlankTileAsset.Png()
        );
    }

    /// <summary>
    /// Takes a file out of <c>assets.json</c> and deletes it. Like an import, this happens at once.
    /// </summary>
    /// <returns>The remaining assets of the game.</returns>
    /// <exception cref="ProjectFolderException">The game still uses the file.</exception>
    public AssetCatalog Remove(AssetId id)
    {
        const string Manifest = "assets.json";
        if (!Matches(Manifest))
        {
            throw new ProjectFolderException("assets.json changed outside the editor. Open the project again.");
        }

        var root = Parse(Manifest);
        var list = root["assets"] as JsonArray ?? [];
        var entry = list.FirstOrDefault(node =>
            Guid.TryParse((string?)node?["id"], out var candidate) && candidate == id.Value
        );
        if (entry is null)
        {
            return Snapshot.Assets;
        }

        list.Remove(entry);
        var original = File.ReadAllBytes(Full(Manifest));
        var bytes = Serialize(root);
        Write(Full(Manifest), bytes);
        try
        {
            // Compiling again is what proves nothing on disk still points at the file.
            var assets = Open(Path).Snapshot.Assets;
            _seen[Manifest] = ContentHash.From(bytes);
            Snapshot = Snapshot.WithAssets(assets);
            File.Delete(Full($"assets/{(string)entry["path"]!}"));
            return assets;
        }
        catch
        {
            Write(Full(Manifest), original);
            throw;
        }
    }

    private AssetCatalog AddAsset(Guid id, string path, JsonObject entry, byte[] content)
    {
        const string Manifest = "assets.json";
        entry["id"] = id.ToString("D");
        entry["path"] = path;
        if (!Matches(Manifest))
        {
            throw new ProjectFolderException("assets.json changed outside the editor. Open the project again.");
        }

        var exists = File.Exists(Full(Manifest));
        var original = exists ? File.ReadAllBytes(Full(Manifest)) : null;
        var root = exists ? Parse(Manifest) : [];
        if (root["assets"] is not JsonArray list)
        {
            root["assets"] = list = [];
        }

        list.Add(entry);
        var bytes = Serialize(root);
        var asset = Full($"assets/{path}");
        try
        {
            Write(asset, content);
            Write(Full(Manifest), bytes);
            var assets = Open(Path).Snapshot.Assets;
            _seen[Manifest] = ContentHash.From(bytes);
            Snapshot = Snapshot.WithAssets(assets);
            return assets;
        }
        catch
        {
            File.Delete(asset);
            if (original is null)
            {
                File.Delete(Full(Manifest));
            }
            else if (!File.ReadAllBytes(Full(Manifest)).AsSpan().SequenceEqual(original))
            {
                Write(Full(Manifest), original);
            }

            throw;
        }
    }

    // A 3 by 4 sheet needs no animations: the game walks it as it is. Other sizes are cut here.
    private void CutCharacter(string source, string name, JsonObject entry)
    {
        using var codec = SKCodec.Create(source)
            ?? throw new ProjectFolderException("The file is not an image that can be read.");
        var (width, height) = (codec.Info.Width, codec.Info.Height);
        var guess = SheetPatterns.Guess(width, height);
        // RPG Maker names a sheet of one character with a leading $.
        if (guess.Pattern == SheetPatternKind.Walk3x4 && name.TrimStart('!').StartsWith('$', StringComparison.Ordinal))
        {
            guess = new SheetCutOptions(SheetPatternKind.RpgMakerSingle);
        }

        if (guess.Pattern == SheetPatternKind.Strip && width % height != 0)
        {
            throw new ProjectFolderException(
                $"No character layout divides {width}x{height}. A sheet has 3 or 4 columns and 4 rows of equal pictures, or is one row of square ones."
            );
        }

        SheetCut cut;
        try
        {
            cut = SheetPatterns.Build(SheetPatterns.Cut(width, height, guess));
        }
        catch (ArgumentException exception)
        {
            throw new ProjectFolderException(exception.Message, exception);
        }

        var first = cut.Frames[0];
        var (pivotX, pivotY) =
            guess.Pattern == SheetPatternKind.Walk3x4
                ? (0, 0)
                : SheetPatterns.Pivot(first.Width, first.Height, Snapshot.Rules.TileSize);
        var asset = new AssetDescriptor(
            new AssetId(Guid.NewGuid()),
            AssetKind.SpriteSheet,
            ContentHash.From(File.ReadAllBytes(source)),
            width,
            height,
            pivotX,
            pivotY,
            0,
            cut.Frames,
            guess.Pattern == SheetPatternKind.Walk3x4 ? null : cut.Sheet
        );
        foreach (var (key, value) in SheetJson(asset))
        {
            entry[key] = value!.DeepClone();
        }
    }

    private void RejectUnsupported(ContentSnapshot draft)
    {
        // Cuts, animations and pivot are edited here; adding and removing files is an import.
        var sameFiles =
            draft.Assets.Count == Snapshot.Assets.Count
            && draft.Assets.Items.All(asset =>
                Snapshot.Assets.TryGet(asset.Id, out var saved)
                && saved.Kind == asset.Kind
                && saved.ContentHash == asset.ContentHash
                && saved.Width == asset.Width
                && saved.Height == asset.Height
            );
        if (!sameFiles)
        {
            throw new ProjectFolderException(
                "Saving changes to images and sounds into a folder is not supported yet. Nothing was written; undo those changes to save the rest."
            );
        }
    }

    /// <summary>The new bytes of every map file that differs, or <see langword="null"/> to delete one.</summary>
    private Dictionary<string, byte[]?> ChangedMaps(MapCatalog draft)
    {
        var files = Files("maps")
            .ToDictionary(file =>
                Parse(file)["id"]?.GetValue<string>() is { } id && Guid.TryParse(id, out var value) ? value : Guid.Empty
            );
        var before = Snapshot.Maps.Items.ToDictionary(static map => map.Definition.Id.Value);
        var changed = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        foreach (var map in draft.Items)
        {
            var id = map.Definition.Id.Value;
            var bytes = MapFile.Write(map, Effects);
            if (before.Remove(id, out var old) && bytes.AsSpan().SequenceEqual(MapFile.Write(old, Effects)))
            {
                continue;
            }

            changed[files.TryGetValue(id, out var file) ? file : $"maps/{id:N}.json"] = bytes;
        }

        foreach (var removed in before.Keys)
        {
            if (files.TryGetValue(removed, out var file))
            {
                changed[file] = null;
            }
        }

        return changed;
    }

    private void SaveRules(GameRules draft, Dictionary<string, Document> documents)
    {
        if (draft == Snapshot.Rules)
        {
            return;
        }

        var document = Load(documents, "rules.json");
        document.Merge(RulesJson.Write(Snapshot.Rules), RulesJson.Write(draft), document.Root, []);
    }

    private void SaveAssets(AssetCatalog draft, Dictionary<string, Document> documents)
    {
        foreach (var asset in draft.Items)
        {
            var saved = Snapshot.Assets.Get(asset.Id);
            var (before, after) = (SheetJson(saved), SheetJson(asset));
            if (ReferenceEquals(saved, asset) || JsonNode.DeepEquals(before, after))
            {
                continue;
            }

            var document = Load(documents, "assets.json");
            var list = document.Root["assets"] as JsonArray ?? [];
            var index = list.Select(static (node, at) => (node, at))
                .Where(pair => Guid.TryParse((string?)pair.node?["id"], out var id) && id == asset.Id.Value)
                .Select(static pair => (int?)pair.at)
                .FirstOrDefault()
                ?? throw new ProjectFolderException(
                    "assets.json no longer lists an edited sheet. Open the project again."
                );
            document.Merge(before, after, (JsonObject)list[index]!, ["assets", index]);
        }
    }

    // The fields of one assets.json entry that the editor changes.
    private static JsonObject SheetJson(AssetDescriptor asset)
    {
        var json = new JsonObject();
        if (asset.PivotX != 0)
        {
            json["pivotX"] = asset.PivotX;
        }

        if (asset.PivotY != 0)
        {
            json["pivotY"] = asset.PivotY;
        }

        if (!asset.Frames.IsEmpty)
        {
            json["frames"] = new JsonArray([
                .. asset.Frames.Select(static frame =>
                {
                    var written = new JsonObject
                    {
                        ["x"] = frame.X,
                        ["y"] = frame.Y,
                        ["width"] = frame.Width,
                        ["height"] = frame.Height,
                        ["durationTicks"] = frame.DurationTicks,
                    };
                    if (frame.Mirrored)
                    {
                        written["mirrored"] = true;
                    }

                    return (JsonNode)written;
                }),
            ]);
        }

        if (asset.SpriteSheet is { } sheet)
        {
            json["sheet"] = new JsonObject
            {
                ["directions"] = (int)sheet.Directions,
                ["animations"] = new JsonArray([
                    .. sheet.Animations.Select(static clip =>
                    {
                        var written = new JsonObject
                        {
                            ["name"] = clip.Name,
                            ["frames"] = new JsonArray([.. clip.FrameIndices.Select(static index => (JsonNode)index)]),
                            ["loop"] = clip.Loop,
                        };
                        if (clip.FrameTicks is { } ticks)
                        {
                            written["frameTicks"] = ticks;
                        }

                        if (clip.Next is { } next)
                        {
                            written["next"] = next;
                        }

                        if (clip.Marks.Length > 0)
                        {
                            written["marks"] = new JsonArray([
                                .. clip.Marks.Select(static mark =>
                                {
                                    var entry = new JsonObject
                                    {
                                        ["step"] = mark.Step,
                                        ["kind"] = mark.Kind.ToString().ToLowerInvariant(),
                                    };
                                    if (mark.Reference != Guid.Empty)
                                    {
                                        entry["id"] = mark.Reference.ToString("D");
                                    }

                                    return (JsonNode)entry;
                                }),
                            ]);
                        }

                        return (JsonNode)written;
                    }),
                ]),
            };

            if (sheet.Anchors.Length > 0)
            {
                json["sheet"]!["anchors"] = new JsonArray([
                    .. sheet.Anchors.Select(static anchor =>
                    {
                        var entry = new JsonObject
                        {
                            ["pictureX"] = anchor.PictureX,
                            ["pictureY"] = anchor.PictureY,
                            ["point"] = anchor.Point.ToString().ToLowerInvariant(),
                            ["x"] = anchor.X,
                            ["y"] = anchor.Y,
                        };
                        if (anchor.Mirrored)
                        {
                            entry["mirrored"] = true;
                        }

                        return (JsonNode)entry;
                    }),
                ]);
            }
        }

        return json;
    }

    private void SaveDefinitions(ContentSnapshot draft, Dictionary<string, Document> documents)
    {
        var before = DefinitionJson.All(Snapshot.Definitions, Effects);
        var after = DefinitionJson.All(draft.Definitions, Effects);
        var changed = before
            .Keys.Union(after.Keys)
            .Where(key => !JsonNode.DeepEquals(before.GetValueOrDefault(key), after.GetValueOrDefault(key)))
            .ToArray();
        if (changed.Length == 0)
        {
            return;
        }

        var files = Files("definitions");
        foreach (var key in changed)
        {
            var (list, id) = key;
            var found = files
                .Select(file => (File: file, Index: IndexOf(documents, file, list, id)))
                .FirstOrDefault(candidate => candidate.Index >= 0);
            if (found.File is null)
            {
                if (after.TryGetValue(key, out var created))
                {
                    var file = $"definitions/{list}-{id:N}.json";
                    documents[file] = new Document(null, new JsonObject { [list] = new JsonArray(created) });
                }

                continue;
            }

            var document = Load(documents, found.File);
            var entries = (JsonArray)document.Root[list]!;
            if (!after.TryGetValue(key, out var value))
            {
                entries.RemoveAt(found.Index);
                document.Restructured();
            }
            else if (before.TryGetValue(key, out var previous))
            {
                document.Merge(previous, value, (JsonObject)entries[found.Index]!, [list, found.Index]);
            }
        }
    }

    private void SaveLocalization(LocalizationSet draft, Dictionary<string, Document> documents)
    {
        foreach (var locale in Snapshot.Localization.SortedLocales.Union(draft.SortedLocales))
        {
            var before = Entries(Snapshot.Localization, locale);
            var after = Entries(draft, locale);
            if (JsonNode.DeepEquals(before, after))
            {
                continue;
            }

            SaveLocale(locale, before, after, documents);
        }
    }

    /// <summary>A locale may be split over several files: each key is written where it lives.</summary>
    private void SaveLocale(string locale, JsonObject before, JsonObject after, Dictionary<string, Document> documents)
    {
        var files = Files("localization")
            .Where(candidate => ((string?)Parse(candidate)["locale"])?.Trim() == locale)
            .ToArray();
        if (files.Length == 0)
        {
            var created = $"localization/{locale}.json";
            for (var number = 2; File.Exists(Full(created)); number++)
            {
                created = $"localization/{locale}-{number}.json";
            }

            documents[created] = new Document(null, new JsonObject { ["locale"] = locale, ["entries"] = after });
            return;
        }

        var held = files.Select(file => Parse(file)["entries"] as JsonObject ?? []).ToArray();
        var keys = before
            .Select(static entry => entry.Key)
            .Union(after.Select(static entry => entry.Key))
            .Where(key => !JsonNode.DeepEquals(before[key], after[key]));
        foreach (
            var group in keys.GroupBy(key => Math.Max(0, Array.FindIndex(held, entries => entries.ContainsKey(key))))
        )
        {
            var document = Load(documents, files[group.Key]);
            document.Merge(Pick(before, group), Pick(after, group), document.Object("entries"), ["entries"]);
        }
    }

    private static JsonObject Pick(JsonObject source, IEnumerable<string> keys) =>
        new(keys.Where(source.ContainsKey).Select(key => KeyValuePair.Create(key, source[key]?.DeepClone())));

    private static JsonObject Entries(LocalizationSet set, string locale)
    {
        var json = new JsonObject();
        if (set.Locales.TryGetValue(locale, out var catalog))
        {
            foreach (var (key, text) in catalog.EntriesSortedByKey)
            {
                json[key.Value] = text;
            }
        }

        return json;
    }

    private int IndexOf(Dictionary<string, Document> documents, string file, string list, Guid id)
    {
        var root = documents.TryGetValue(file, out var loaded) ? loaded.Root : Parse(file);
        if (root[list] is not JsonArray entries)
        {
            return -1;
        }

        for (var i = 0; i < entries.Count; i++)
        {
            if (Guid.TryParse((string?)entries[i]?["id"], out var candidate) && candidate == id)
            {
                return i;
            }
        }

        return -1;
    }

    private Document Load(Dictionary<string, Document> documents, string file)
    {
        if (!documents.TryGetValue(file, out var document))
        {
            var bytes = File.ReadAllBytes(Full(file));
            document = new Document(bytes, Parse(file));
            documents.Add(file, document);
        }

        return document;
    }

    private JsonObject Parse(string file)
    {
        try
        {
            var bytes = File.ReadAllBytes(Full(file)).AsSpan();
            if (bytes.StartsWith("\uFEFF"u8))
            {
                bytes = bytes[3..];
            }

            return JsonNode.Parse(bytes, documentOptions: Lenient) as JsonObject
                ?? throw new ProjectFolderException($"{file} is not a JSON object.");
        }
        catch (JsonException exception)
        {
            throw new ProjectFolderException($"{file} is not valid JSON: {exception.Message}", exception);
        }
    }

    private string[] Files(string directory)
    {
        var full = Full(directory);
        return Directory.Exists(full)
            ?
            [
                .. Directory
                    .EnumerateFiles(full, "*.json")
                    .Select(file => $"{directory}/{System.IO.Path.GetFileName(file)}")
                    .Order(StringComparer.Ordinal),
            ]
            : [];
    }

    /// <summary>The path of a project file, refused when a link would take it outside the folder.</summary>
    private string Full(string relative)
    {
        try
        {
            return ContentPaths.ResolveInsideProject(Path, relative);
        }
        catch (ContentToolException exception)
        {
            throw new ProjectFolderException(exception.Message, exception);
        }
    }

    /// <summary>Whether another program added, changed or removed a file since this folder was read or saved.</summary>
    /// <exception cref="IOException">A file cannot be read, such as one being written right now.</exception>
    public bool ChangedOutside()
    {
        var now = Fingerprint(Path);
        return now.Count != _seen.Count
            || now.Any(file => !_seen.TryGetValue(file.Key, out var hash) || hash != file.Value);
    }

    private bool Matches(string file) =>
        File.Exists(Full(file))
            ? _seen.TryGetValue(file, out var hash) && hash == ContentHash.From(File.ReadAllBytes(Full(file)))
            : !_seen.ContainsKey(file);

    private static Dictionary<string, ContentHash> Fingerprint(string root) =>
        Directory
            .EnumerateFiles(root, "*.json", SearchOption.AllDirectories)
            .ToDictionary(
                file => System.IO.Path.GetRelativePath(root, file).Replace('\\', '/'),
                file => ContentHash.From(File.ReadAllBytes(file)),
                StringComparer.Ordinal
            );

    /// <summary>Replaces a file through a temporary sibling, so a crash leaves the old or the new one.</summary>
    internal static void Write(string target, byte[] bytes)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
        var temporary = target + ".tmp";
        // A link left at the temporary name is removed, never written through.
        File.Delete(temporary);
        using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, target, overwrite: true);
    }

    internal static byte[] Serialize(JsonNode node) => Encoding.UTF8.GetBytes(node.ToJsonString(Format) + "\n");

    /// <summary>One file being saved: its original text, its new tree, and the values that changed.</summary>
    private sealed class Document(byte[]? original, JsonObject root)
    {
        private readonly List<(object[] Path, string Value)> _values = [];
        private bool _restructured = original is null;

        public JsonObject Root { get; } = root;

        public bool IsEmpty => Root.All(static property => property.Value is JsonArray { Count: 0 });

        /// <summary>Whether a field a person wrote with other casing is the same field.</summary>
        public bool IgnoreNameCase { get; set; }

        public void Restructured() => _restructured = true;

        /// <summary>The named object of the root, added when the file has none.</summary>
        public JsonObject Object(string name)
        {
            if (Root[name] is not JsonObject value)
            {
                Root[name] = value = [];
                _restructured = true;
            }

            return value;
        }

        /// <summary>Applies the difference between two versions of an object to the file's object.</summary>
        public void Merge(JsonObject before, JsonObject after, JsonObject target, object[] path)
        {
            foreach (var name in before.Select(static p => p.Key).Union(after.Select(static p => p.Key)).ToArray())
            {
                var old = before[name];
                var value = after[name];
                if (JsonNode.DeepEquals(old, value))
                {
                    continue;
                }

                var written = IgnoreNameCase
                    ? target
                        .Select(static p => p.Key)
                        .FirstOrDefault(key => string.Equals(key, name, StringComparison.OrdinalIgnoreCase))
                        ?? name
                    : name;
                object[] child = [.. path, written];
                var existing = target[written];
                if (old is JsonObject oldObject && value is JsonObject newObject && existing is JsonObject fileObject)
                {
                    Merge(oldObject, newObject, fileObject, child);
                }
                else if (
                    old is JsonArray oldArray
                    && value is JsonArray newArray
                    && existing is JsonArray fileArray
                    && oldArray.Count == newArray.Count
                    && fileArray.Count == newArray.Count
                    && newArray.All(static entry => entry is JsonObject)
                )
                {
                    for (var i = 0; i < newArray.Count; i++)
                    {
                        Merge(
                            (JsonObject)oldArray[i]!,
                            (JsonObject)newArray[i]!,
                            (JsonObject)fileArray[i]!,
                            [.. child, i]
                        );
                    }
                }
                else if (value is null)
                {
                    target.Remove(written);
                    _restructured = true;
                }
                else
                {
                    _restructured |= existing is null || existing is not JsonValue || value is not JsonValue;
                    target[written] = value.DeepClone();
                    _values.Add((child, value.ToJsonString(Format)));
                }
            }
        }

        /// <summary>Replaces single values in place when possible, and otherwise rewrites the file.</summary>
        public byte[] Render()
        {
            if (_restructured)
            {
                return Serialize(Root);
            }

            var bytes = original!;
            foreach (var (path, value) in _values)
            {
                if (!JsonSplice.TryLocate(bytes, path, out var start, out var length))
                {
                    return Serialize(Root);
                }

                bytes = [.. bytes.AsSpan(0, start), .. Encoding.UTF8.GetBytes(value), .. bytes.AsSpan(start + length)];
            }

            return bytes;
        }
    }
}
