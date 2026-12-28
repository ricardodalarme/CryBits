using System.Text.Json;
using System.Text.Json.Nodes;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Content.Pipeline.Workspace.Validation;
using CryBits.Content.Validation;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Tools;

/// <summary>
/// One open game project edited through typed workspace operations.
/// </summary>
/// <remarks>
/// <para>
/// The project holds the same immutable base snapshot, <see cref="ProjectSession"/> edit overlay,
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
public sealed partial class ContentProject : IDisposable
{
    private readonly ProjectFolderStore _store;
    private readonly ContentVocabulary _effects;
    private readonly ProjectSession _session;

    private ContentProject(ProjectFolder folder, ContentVocabulary effects)
    {
        Folder = folder;
        _effects = effects;
        _store = new ProjectFolderStore(folder);
        _session = new ProjectSession(folder.Snapshot, _store, effects);
    }

    /// <summary>The project folder this session writes to.</summary>
    public ProjectFolder Folder { get; }

    /// <summary>The absolute path of the project folder.</summary>
    public string Root => Folder.Path;

    /// <summary>The current draft snapshot, including staged edits.</summary>
    /// <exception cref="InvalidOperationException">
    /// The draft holds changes without a revision to materialize them under.
    /// </exception>
    public ContentSnapshot Snapshot => _session.BuildDraftSnapshot();

    /// <summary>The documents that differ from the opened snapshot, in stable path order.</summary>
    public IReadOnlyList<DocumentPath> DirtyDocuments => _session.DirtyDocuments;

    /// <summary>Whether the session has edits that can be undone.</summary>
    public bool CanUndo => _session.CanUndo;

    /// <summary>The number of undo groups in the session.</summary>
    public int UndoDepth => _session.UndoDepth;

    /// <inheritdoc />
    public void Dispose() => _session.Dispose();

    /// <summary>Opens an existing project folder.</summary>
    /// <param name="path">The project folder path.</param>
    /// <param name="effects">
    /// The effect registry that recognizes custom effects, or <see langword="null"/> for built-ins.
    /// </param>
    /// <returns>A session over the opened project.</returns>
    /// <exception cref="ProjectFolderException">The folder cannot be opened as a valid project.</exception>
    public static ContentProject Open(string path, ContentVocabulary? effects = null)
    {
        var registry = effects ?? ContentVocabulary.BuiltIn;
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
    public static ContentProject Create(string path, ContentProjectTemplate template, ContentVocabulary? effects = null)
    {
        var registry = effects ?? ContentVocabulary.BuiltIn;
        var folder = template switch
        {
            ContentProjectTemplate.Empty => ProjectFolder.CreateEmpty(path, registry),
            ContentProjectTemplate.Starter => ProjectFolder.Create(path, registry),
            _ => throw new ArgumentOutOfRangeException(nameof(template), template, "Unknown project template."),
        };
        return new ContentProject(folder, registry);
    }

    /// <summary>Checks the draft, the interface project included.</summary>
    public WorkspaceValidationResult Validate() => _session.Validate();

    /// <summary>Checks the draft, the interface project included.</summary>
    /// <param name="cancellationToken">Cancels the check.</param>
    public WorkspaceValidationResult Validate(CancellationToken cancellationToken) =>
        _session.Validate(cancellationToken);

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
                exception
            );
        }

        ReadOnlySpan<byte> text = bytes;
        if (text.StartsWith("\uFEFF"u8))
        {
            text = text[3..];
        }

        JsonObject root;
        try
        {
            root =
                JsonNode.Parse(
                    text,
                    documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip }
                ) as JsonObject
                ?? throw new ContentToolException(
                    "content.asset.manifest-invalid",
                    "assets.json must be a JSON object."
                );
        }
        catch (JsonException exception)
        {
            throw new ContentToolException(
                "content.asset.manifest-invalid",
                FormattableString.Invariant($"assets.json is not valid JSON: {exception.Message}"),
                exception
            );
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
            FormattableString.Invariant($"assets.json field '{field}' must be a string.")
        );
    }

    /// <summary>Applies edits as one undo step and saves when the draft has no errors.</summary>
    /// <param name="edits">The edits.</param>
    public ContentEditResult ApplyEdits(IReadOnlyList<WorkspaceEdit> edits)
    {
        ArgumentNullException.ThrowIfNull(edits);
        if (edits.Count == 0)
        {
            throw new ContentToolException("content.edit.empty", "No workspace edits were supplied.");
        }

        var depth = _session.UndoDepth;
        try
        {
            _session.ApplyAll(edits);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            throw new ContentToolException("content.edit.rejected", exception.Message, exception);
        }

        if (_session.UndoDepth == depth)
        {
            return new ContentEditResult(false, [], ValidateContent());
        }

        return Finish(rollback: _session.Undo);
    }

    /// <summary>Takes back the last steps and saves the result.</summary>
    /// <param name="steps">How many.</param>
    public ContentEditResult Undo(int steps = 1)
    {
        if (steps < 1)
        {
            throw new ContentToolException(
                "content.undo.invalid-steps",
                FormattableString.Invariant($"Undo steps must be at least 1, but it is {steps}.")
            );
        }

        var depth = _session.UndoDepth;
        if (steps > depth)
        {
            throw new ContentToolException(
                "content.undo.empty",
                FormattableString.Invariant(
                    $"There {(depth == 1 ? "is" : "are")} only {depth} change group(s) to undo, but {steps} were requested."
                )
            );
        }

        Repeat(_session.Undo, steps);
        if (ValidateContent().HasErrors)
        {
            Repeat(_session.Redo, steps);
            throw new ContentToolException(
                "content.undo.invalid-draft",
                "The undo would leave a draft with validation errors, so nothing was changed. Fix the draft or use revert_all."
            );
        }

        return Finish(rollback: () => Repeat(_session.Redo, steps));
    }

    /// <summary>Takes back every step since the project was opened and saves the result.</summary>
    public ContentEditResult RevertAll()
    {
        var steps = _session.UndoDepth;
        if (steps == 0)
        {
            return new ContentEditResult(false, [], ValidateContent());
        }

        Repeat(_session.Undo, steps);
        return Finish(rollback: () => Repeat(_session.Redo, steps));
    }

    private static void Repeat(Action step, int count)
    {
        for (var index = 0; index < count; index++)
        {
            step();
        }
    }

    private WorkspaceValidationResult ValidateContent() =>
        WorkspaceValidationResult.FromReport(ContentValidator.Validate(Snapshot, _effects));

    // A draft with errors is kept unsaved; a save that fails takes the step back.
    private ContentEditResult Finish(Action rollback)
    {
        var saved = _session.Save();
        switch (saved.Outcome)
        {
            case SaveOutcome.Saved:
                return new ContentEditResult(true, _store.WrittenFiles, ValidateContent());
            case SaveOutcome.NothingToSave:
                return new ContentEditResult(true, [], ValidateContent());
            case SaveOutcome.ValidationBlocked:
                return new ContentEditResult(false, [], ValidateContent());
        }

        rollback();
        throw saved.Outcome == SaveOutcome.Conflict
            ? new ContentToolException(
                "project.changed",
                $"{saved.Message} Reopen the project before editing those files."
            )
            : new ContentToolException("project.save-failed", saved.Message);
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
