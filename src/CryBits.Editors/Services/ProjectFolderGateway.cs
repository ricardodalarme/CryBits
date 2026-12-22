using CryBits.Content.Catalogs;
using CryBits.Content.Workspace;
using CryBits.Content.Workspace.Editing;
using CryBits.Content.Workspace.Folders;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;

namespace CryBits.Editors.Services;

/// <summary>
/// Lets one workspace session edit a project folder: opening reads the folder and publishing saves it.
/// No service or database is involved.
/// </summary>
public sealed class ProjectFolderGateway : IContentServiceGateway
{
    private const string ErrorCode = "project_folder";

    private readonly ProjectFolder _folder;

    /// <summary>Creates the gateway over an opened folder.</summary>
    public ProjectFolderGateway(ProjectFolder folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        _folder = folder;
    }

    /// <summary>The absolute folder path.</summary>
    public string Path => _folder.Path;

    /// <summary>The files another program changed, when the last save was refused for that reason.</summary>
    public IReadOnlyList<string> ChangedFiles { get; private set; } = [];

    /// <summary>Lets the next save apply its edits to externally changed files.</summary>
    public bool OverwriteExternalChanges { get; set; }

    /// <inheritdoc />
    public Task<ContentSnapshot> OpenBaseAsync(ContentRevision revision, CancellationToken ct = default) =>
        Task.FromResult(_folder.Snapshot);

    /// <inheritdoc />
    public async Task<EditorPublishReceipt> PublishDraftAsync(
        ContentRevision baseRevision,
        ContentRevision candidateRevision,
        IReadOnlyList<WorkspaceEdit> edits,
        IReadOnlyList<ContentHash> assetHashes,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(edits);
        var overwrite = OverwriteExternalChanges;
        OverwriteExternalChanges = false;
        ChangedFiles = [];
        var revision = ContentRevision.New();

        try
        {
            await Task.Run(
                    () =>
                    {
                        var workspace = ContentWorkspace.Open(_folder.Snapshot);
                        workspace.AssignDraftRevision(revision);
                        foreach (var edit in edits)
                        {
                            workspace.Apply(edit);
                        }

                        _folder.Save(workspace.BuildDraftSnapshot(), overwrite);
                    },
                    ct)
                .ConfigureAwait(false);
        }
        catch (ProjectFolderChangedException exception)
        {
            ChangedFiles = exception.Files;
            throw new EditorContentConflictException(exception.Message, exception);
        }
        catch (Exception exception) when (exception is ProjectFolderException or IOException or UnauthorizedAccessException)
        {
            throw new EditorContentServiceException(ErrorCode, exception.Message, exception);
        }

        return new EditorPublishReceipt(
            new EditorRevisionRecord(revision, baseRevision, "saved", string.Empty, string.Empty, string.Empty, false),
            []);
    }

    /// <inheritdoc />
    /// <remarks>
    /// A folder has nothing to upload to. Imports no document uses are ignored, and a draft whose assets
    /// changed is refused by the save itself.
    /// </remarks>
    public Task<bool> HasAssetAsync(ContentHash hash, CancellationToken ct = default) => Task.FromResult(true);

    /// <inheritdoc />
    public Task UploadAssetAsync(ContentHash hash, Stream content, CancellationToken ct = default) =>
        throw new EditorContentServiceException(ErrorCode, "Importing images into a folder is not supported yet.");

    /// <inheritdoc />
    public Task<EditorRevisionRecord> PromoteAsync(ContentRevision revision, CancellationToken ct = default) =>
        throw new EditorContentServiceException(ErrorCode, "A project folder has no revisions. Use Git.");

    /// <inheritdoc />
    public Task<EditorRevisionRecord> RollbackAsync(ContentRevision revision, CancellationToken ct = default) =>
        throw new EditorContentServiceException(ErrorCode, "A project folder has no revisions. Use Git.");

    /// <inheritdoc />
    public Task<IReadOnlyList<EditorRevisionRecord>> ListRevisionsAsync(int limit, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<EditorRevisionRecord>>([]);

    /// <inheritdoc />
    public void Dispose()
    {
    }
}
