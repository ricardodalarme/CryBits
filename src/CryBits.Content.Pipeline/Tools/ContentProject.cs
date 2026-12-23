using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Authoring;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Workspace;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Pipeline.Workspace.Validation;
using CryBits.Core.Ids;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CryBits.Content.Pipeline.Tools;

/// <summary>
/// One open game project edited through typed workspace operations.
/// </summary>
/// <remarks>
/// <para>
/// The project holds the same immutable base snapshot, <see cref="ContentWorkspace"/> edit overlay,
/// validation, and folder save the editor uses. Each tool operation is a group of workspace edits;
/// groups are replayed from the base snapshot so undo removes a whole group (for example a map and its
/// localized name) as one step.
/// </para>
/// <para>
/// A draft with blocking validation errors stays in memory and is not written to the project folder.
/// Fixing the error and applying the next edit saves the whole valid draft, while undo can still
/// return to the last valid saved state. This mirrors the editor's validation-before-save rule.
/// </para>
/// </remarks>
public sealed partial class ContentProject
{
    private readonly ProjectFolder _folder;
    private readonly EffectRegistry _effects;
    private readonly ContentSnapshot _baseSnapshot;
    private readonly List<IReadOnlyList<WorkspaceEdit>> _operations = [];
    private ContentWorkspace _workspace;
    private ContentSnapshot? _snapshot;

    private ContentProject(ProjectFolder folder, EffectRegistry effects)
    {
        _folder = folder;
        _effects = effects;
        _baseSnapshot = folder.Snapshot;
        _workspace = ContentWorkspace.Open(_baseSnapshot, _effects);
    }

    /// <summary>The project folder this session writes to.</summary>
    public ProjectFolder Folder => _folder;

    /// <summary>The absolute path of the project folder.</summary>
    public string Root => _folder.Path;

    /// <summary>The current draft snapshot, including staged edits.</summary>
    /// <exception cref="InvalidOperationException">
    /// The draft holds changes without a revision to materialize them under.
    /// </exception>
    public ContentSnapshot Snapshot => _snapshot ??= _workspace.BuildDraftSnapshot();

    /// <summary>The documents that differ from the opened snapshot, in stable path order.</summary>
    public IReadOnlyList<DocumentPath> DirtyDocuments => _workspace.DirtyDocuments;

    /// <summary>Whether the session has edits that can be undone.</summary>
    public bool CanUndo => _operations.Count > 0;

    /// <summary>The number of undo groups in the session.</summary>
    public int UndoDepth => _operations.Count;

    /// <summary>Opens an existing project folder.</summary>
    /// <param name="path">The project folder path.</param>
    /// <param name="effects">
    /// The effect registry that recognizes custom effects, or <see langword="null"/> for built-ins.
    /// </param>
    /// <returns>A session over the opened project.</returns>
    /// <exception cref="ProjectFolderException">The folder cannot be opened as a valid project.</exception>
    public static ContentProject Open(string path, EffectRegistry? effects = null)
    {
        var registry = effects ?? EffectRegistry.BuiltIn;
        return new ContentProject(ProjectFolder.Open(path, registry), registry);
    }

    /// <summary>Creates a new project folder from a template and opens it.</summary>
    /// <param name="path">The new or empty folder path.</param>
    /// <param name="template">Whether to write the starter game or a minimal empty project.</param>
    /// <param name="effects">
    /// The effect registry that recognizes custom effects, or <see langword="null"/> for built-ins.
    /// </param>
    /// <returns>A session over the new project.</returns>
    /// <exception cref="ProjectFolderException">The folder is not empty or cannot be compiled.</exception>
    public static ContentProject Create(
        string path,
        ContentProjectTemplate template,
        EffectRegistry? effects = null)
    {
        var registry = effects ?? EffectRegistry.BuiltIn;
        var folder = template switch
        {
            ContentProjectTemplate.Empty => ProjectFolder.CreateEmpty(path, registry),
            ContentProjectTemplate.Starter => ProjectFolder.Create(path, registry),
            _ => throw new ArgumentOutOfRangeException(nameof(template), template, "Unknown project template."),
        };
        return new ContentProject(folder, registry);
    }

    /// <summary>Validates the current draft snapshot and the interface folder.</summary>
    /// <returns>The validation result in canonical diagnostic order.</returns>
    public WorkspaceValidationResult Validate() => WithInterfaceCheck(_workspace.Validate(), CancellationToken.None);

    /// <summary>Validates the current draft snapshot and the interface folder.</summary>
    /// <param name="cancellationToken">Cancels the validation pass.</param>
    /// <returns>The validation result in canonical diagnostic order.</returns>
    public WorkspaceValidationResult Validate(CancellationToken cancellationToken) =>
        WithInterfaceCheck(_workspace.Validate(cancellationToken), cancellationToken);

    /// <summary>Reads the asset manifest with the same lenient JSON rules the folder writer uses.</summary>
    /// <returns>The manifest entries in file order.</returns>
    /// <exception cref="ContentToolException">
    /// The manifest cannot be read, is not a JSON object, or has a non-string identity, path, or kind.
    /// </exception>
    public IReadOnlyList<ManifestAssetEntry> ReadAssetManifest()
    {
        var manifestPath = ContentPaths.ResolveInsideProject(Root, "assets.json");
        if (!File.Exists(manifestPath))
        {
            return [];
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(manifestPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new ContentToolException(
                "content.asset.manifest-read-failed",
                FormattableString.Invariant($"assets.json could not be read: {exception.Message}"),
                exception);
        }

        ReadOnlySpan<byte> text = bytes;
        if (text.StartsWith("\uFEFF"u8))
        {
            text = text[3..];
        }

        JsonObject root;
        try
        {
            root = JsonNode.Parse(
                    text,
                    documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip }) as JsonObject
                ?? throw new ContentToolException("content.asset.manifest-invalid", "assets.json must be a JSON object.");
        }
        catch (JsonException exception)
        {
            throw new ContentToolException(
                "content.asset.manifest-invalid",
                FormattableString.Invariant($"assets.json is not valid JSON: {exception.Message}"),
                exception);
        }

        if (root["assets"] is not JsonArray list)
        {
            return [];
        }

        var entries = new List<ManifestAssetEntry>();
        foreach (var node in list)
        {
            if (node is not JsonObject entry)
            {
                continue;
            }

            var idText = ManifestString(entry, "id");
            var path = ManifestString(entry, "path");
            var kind = ManifestString(entry, "kind");
            if (idText is null || path is null || !Guid.TryParse(idText, out var id) || id == Guid.Empty)
            {
                continue;
            }

            entries.Add(new ManifestAssetEntry(new AssetId(id), path, kind));
        }

        return entries;
    }

    private static string? ManifestString(JsonObject entry, string field)
    {
        if (entry[field] is not { } node)
        {
            return null;
        }

        if (node is JsonValue value && value.TryGetValue<string>(out var text))
        {
            return text;
        }

        throw new ContentToolException(
            "content.asset.manifest-invalid",
            FormattableString.Invariant($"assets.json field '{field}' must be a string."));
    }

    /// <summary>Applies one group of workspace edits, validates it, and saves when valid.</summary>
    /// <param name="edits">The typed edits forming one undoable change.</param>
    /// <returns>Whether the folder was saved and the validation diagnostics.</returns>
    /// <exception cref="ContentToolException">The edits were rejected or the folder could not be saved.</exception>
    public ContentEditResult ApplyEdits(IReadOnlyList<WorkspaceEdit> edits)
    {
        ArgumentNullException.ThrowIfNull(edits);
        if (edits.Count == 0)
        {
            throw new ContentToolException("content.edit.empty", "No workspace edits were supplied.");
        }

        var before = _workspace.Diff();
        try
        {
            foreach (var edit in edits)
            {
                _workspace.Apply(edit);
            }
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            Rebuild();
            throw new ContentToolException("content.edit.rejected", exception.Message, exception);
        }

        _snapshot = null;
        if (before.Changes.SequenceEqual(_workspace.Diff().Changes))
        {
            return new ContentEditResult(false, [], _workspace.Validate());
        }

        _operations.Add([.. edits]);
        try
        {
            return Finish();
        }
        catch
        {
            _operations.RemoveAt(_operations.Count - 1);
            Rebuild();
            throw;
        }
    }

    /// <summary>Undoes the most recent groups of edits.</summary>
    /// <param name="steps">How many groups to undo, at least one.</param>
    /// <returns>Whether the folder was saved and the validation diagnostics.</returns>
    /// <exception cref="ContentToolException">There are fewer groups than requested or saving failed.</exception>
    public ContentEditResult Undo(int steps = 1)
    {
        if (steps < 1)
        {
            throw new ContentToolException(
                "content.undo.invalid-steps",
                FormattableString.Invariant($"Undo steps must be at least 1, but it is {steps}."));
        }

        if (steps > _operations.Count)
        {
            throw new ContentToolException(
                "content.undo.empty",
                FormattableString.Invariant(
                    $"There {( _operations.Count == 1 ? "is" : "are")} only {_operations.Count} change group(s) to undo, but {steps} were requested."));
        }

        var removed = _operations.GetRange(_operations.Count - steps, steps);
        _operations.RemoveRange(_operations.Count - steps, steps);
        Rebuild();
        if (_workspace.Validate().HasErrors)
        {
            _operations.AddRange(removed);
            Rebuild();
            throw new ContentToolException(
                "content.undo.invalid-draft",
                "The undo would leave a draft with validation errors, so nothing was changed. Fix the draft or use revert_all.");
        }

        try
        {
            return Finish();
        }
        catch
        {
            _operations.AddRange(removed);
            Rebuild();
            throw;
        }
    }

    /// <summary>Discards every staged edit and saves the opened snapshot back to the folder.</summary>
    /// <returns>Whether the folder was saved and the validation diagnostics.</returns>
    /// <exception cref="ContentToolException">The folder could not be saved.</exception>
    public ContentEditResult RevertAll()
    {
        if (_operations.Count == 0)
        {
            return new ContentEditResult(false, [], _workspace.Validate());
        }

        var removed = _operations.ToArray();
        _operations.Clear();
        Rebuild();
        try
        {
            return Finish();
        }
        catch
        {
            _operations.AddRange(removed);
            Rebuild();
            throw;
        }
    }

    /// <summary>Discards staged edits without writing the folder.</summary>
    /// <remarks>Used by tests and hosts that close a session without saving.</remarks>
    public void DiscardChanges()
    {
        _operations.Clear();
        Rebuild();
    }

    private WorkspaceValidationResult WithInterfaceCheck(
        WorkspaceValidationResult result,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var diagnostics = new CompileDiagnosticBag();
        UiProjectLoader.Validate(Root, diagnostics);
        return WorkspaceValidationResult.WithDiagnostics(result, diagnostics.ToImmutableSorted());
    }

    private ContentEditResult Finish()
    {
        var validation = _workspace.Validate();
        if (validation.HasErrors)
        {
            return new ContentEditResult(false, [], validation);
        }

        try
        {
            var files = _folder.Save(Snapshot);
            return new ContentEditResult(true, files, validation);
        }
        catch (ProjectFolderChangedException exception)
        {
            throw new ContentToolException(
                "project.changed",
                $"{exception.Message} Reopen the project before editing those files.",
                exception);
        }
        catch (ProjectFolderException exception)
        {
            throw new ContentToolException("project.save-failed", exception.Message, exception);
        }
    }

    private void Rebuild()
    {
        _workspace = ContentWorkspace.Open(_baseSnapshot, _effects);
        foreach (var operation in _operations)
        {
            foreach (var edit in operation)
            {
                _workspace.Apply(edit);
            }
        }

        _snapshot = null;
    }
}

/// <summary>One asset entry read from the project's assets.json manifest.</summary>
/// <param name="Id">The asset identity.</param>
/// <param name="Path">The asset path relative to the assets folder.</param>
/// <param name="Kind">The manifest kind text, when present.</param>
public sealed record ManifestAssetEntry(AssetId Id, string Path, string? Kind);

/// <summary>The template used to create a new project folder.</summary>
public enum ContentProjectTemplate
{
    /// <summary>A minimal valid project with rules, an empty asset manifest, and one locale.</summary>
    Empty = 0,

    /// <summary>The small starter game with a potion definition, asset, and localization.</summary>
    Starter = 1,
}
