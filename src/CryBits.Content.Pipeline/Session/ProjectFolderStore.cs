using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Authoring;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Pipeline.Folders;
using CryBits.Core.Diagnostics;

namespace CryBits.Content.Pipeline.Session;

/// <summary>Saves a session into its game folder.</summary>
public sealed class ProjectFolderStore : IContentStore
{
    private readonly ProjectFolder _folder;

    /// <summary>Creates the store of an open folder.</summary>
    /// <param name="folder">The folder.</param>
    public ProjectFolderStore(ProjectFolder folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        _folder = folder;
    }

    /// <summary>The folder.</summary>
    public ProjectFolder Folder => _folder;

    /// <summary>The files another program changed, after a save that was refused for them.</summary>
    public IReadOnlyList<string> ChangedFiles { get; private set; } = [];

    /// <summary>The files the last successful save wrote or removed.</summary>
    public IReadOnlyList<string> WrittenFiles { get; private set; } = [];

    /// <summary>Lets the next save write over files another program changed.</summary>
    public bool OverwriteExternalChanges { get; set; }

    /// <inheritdoc />
    public void Save(ContentSnapshot draft)
    {
        var overwrite = OverwriteExternalChanges;
        OverwriteExternalChanges = false;
        ChangedFiles = [];
        WrittenFiles = [];
        try
        {
            WrittenFiles = _folder.Save(draft, overwrite);
        }
        catch (ProjectFolderChangedException exception)
        {
            ChangedFiles = exception.Files;
            throw new ContentConflictException(exception.Message, exception);
        }
        catch (Exception exception) when (exception is ProjectFolderException or IOException or UnauthorizedAccessException)
        {
            throw new ContentStoreException(exception.Message, exception);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<Diagnostic> Check()
    {
        var diagnostics = new CompileDiagnosticBag();
        UiProjectLoader.Validate(_folder.Path, diagnostics, _folder.Effects);
        return diagnostics.ToImmutableSorted();
    }
}
