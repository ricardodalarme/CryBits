using CryBits.Content.Catalogs;
using CryBits.Editors.Folders;

namespace CryBits.Editors.Services;

/// <summary>Keeps a session's game in a project folder.</summary>
public sealed class ProjectFolderStore : IContentStore
{
    private readonly ProjectFolder _folder;

    /// <summary>Creates the store over an opened folder.</summary>
    public ProjectFolderStore(ProjectFolder folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        _folder = folder;
    }

    /// <summary>The opened folder.</summary>
    public ProjectFolder Folder => _folder;

    /// <summary>The files another program changed, when the last save was refused for that reason.</summary>
    public IReadOnlyList<string> ChangedFiles { get; private set; } = [];

    /// <summary>Lets the next save apply its edits to externally changed files.</summary>
    public bool OverwriteExternalChanges { get; set; }

    /// <inheritdoc />
    public async Task SaveAsync(ContentSnapshot draft, CancellationToken ct = default)
    {
        var overwrite = OverwriteExternalChanges;
        OverwriteExternalChanges = false;
        ChangedFiles = [];
        try
        {
            await Task.Run(() => _folder.Save(draft, overwrite), ct).ConfigureAwait(false);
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
}
