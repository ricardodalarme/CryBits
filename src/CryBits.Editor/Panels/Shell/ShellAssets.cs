using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Folders;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Usage;
using CryBits.Editor.Rendering;
using CryBits.Editor.Ui.Dialogs;

namespace CryBits.Editor.Panels.Shell;

/// <summary>Importing and removing the images and sounds of the open game folder.</summary>
public sealed class ShellAssets
{
    private readonly ShellViewModel _shell;
    private readonly IEditorDialogs _dialogs;
    private readonly EditorAssetImageSource _images;

    internal ShellAssets(ShellViewModel shell, IEditorDialogs dialogs, EditorAssetImageSource images)
    {
        _shell = shell;
        _dialogs = dialogs;
        _images = images;
    }

    /// <summary>Copies an image or sound into the open folder and lists it in the game.</summary>
    public Task ImportAssetAsync(string file, AssetUse use) =>
        ImportAsync(folder => (folder.Import(file, use), Path.GetFileName(file)));

    /// <summary>Puts single pictures together into one character sheet and adds it to the game.</summary>
    public async Task ImportPicturesAsync(IReadOnlyList<string> files)
    {
        var made = default(AssetId);
        IReadOnlyList<string> notes = [];
        await ImportAsync(folder =>
            {
                var result = folder.ImportPictures(files);
                (made, notes) = (result.Sheet, result.Notes);
                return (result.Assets, FormattableString.Invariant($"{files.Count} pictures as one sheet"));
            })
            .ConfigureAwait(true);
        if (!made.IsEmpty)
        {
            _shell.AnimationsModule.Choose(made, notes);
        }
    }

    // The author knows things by name, not by the file each is saved in.
    private static string NameOf(ContentSnapshot content, AssetUsage usage)
    {
        var id = usage.Path.Id;
        var name = ContentType.Find(usage.Kind) is { } type
            ? DefinitionNames.Find(content, type, id)
            : DefinitionNames.FindMap(content, id);
        return FormattableString.Invariant($"{name ?? usage.Path.ToString()} ({usage.Description})");
    }

    /// <summary>Removes an image or sound nothing uses, after asking.</summary>
    public async Task RemoveAssetAsync(AssetId id)
    {
        var session = _shell.Session;
        var store = _shell.Projects.Folder;
        if (_shell.IsBusy || !session.TryGetDraftSnapshot(out var draft))
        {
            return;
        }

        // Removing is immediate, so what the saved files say counts as much as the draft.
        foreach (var content in new[] { draft, store.Folder.Snapshot })
        {
            var decision = AssetRemovalPolicy.Evaluate(id, AssetUsageIndex.Build(content), usage =>
                NameOf(content, usage)
            );
            if (!decision.CanRemove)
            {
                _shell.StatusMessage = decision.Message;
                return;
            }
        }

        var name = Path.GetFileName(_images.FileOf(id)) ?? "this file";
        if (
            !await _dialogs
                .ConfirmAsync("Remove file", $"Delete {name} from the game folder? This cannot be undone.")
                .ConfigureAwait(true)
        )
        {
            return;
        }

        try
        {
            var assets = store.Folder.Remove(id);
            _images.Open(store.Folder.Path);
            session.ReplaceAssets(assets);
            _shell.AssetsModule.Show(session);
            _shell.StatusMessage = $"Removed {name}.";
            _ = _shell.Checking.ValidateAfterEditAsync();
        }
        catch (Exception exception)
            when (exception is ProjectFolderException or IOException or UnauthorizedAccessException)
        {
            await _dialogs.ShowBlockingErrorAsync("Cannot remove", exception.Message).ConfigureAwait(true);
        }
    }

    internal AssetId? EnsureBlankTile()
    {
        var session = _shell.Session;
        var store = _shell.Projects.Folder;
        try
        {
            if (!store.Folder.Snapshot.Assets.TryGet(BlankTileAsset.Id, out _))
            {
                var assets = store.Folder.EnsureBlankTile();
                _images.Open(store.Folder.Path);
                session.ReplaceAssets(assets);
                _shell.AssetsModule.Show(session);
            }

            return BlankTileAsset.Id;
        }
        catch (Exception exception)
            when (exception is ProjectFolderException or IOException or UnauthorizedAccessException)
        {
            _shell.StatusMessage = exception.Message;
            return null;
        }
    }

    private async Task ImportAsync(Func<ProjectFolder, (Content.Assets.AssetCatalog Assets, string What)> import)
    {
        var session = _shell.Session;
        var store = _shell.Projects.Folder;
        if (_shell.IsBusy)
        {
            _shell.StatusMessage = "Wait for the current operation to finish, then import again.";
            return;
        }

        _shell.IsBusy = true;
        try
        {
            var (assets, what) = await Task.Run(() => import(store.Folder)).ConfigureAwait(true);
            _images.Open(store.Folder.Path);
            session.ReplaceAssets(assets);
            _shell.AssetsModule.Show(session);
            _shell.StatusMessage = $"Imported {what}.";
            _ = _shell.Checking.ValidateAfterEditAsync();
        }
        catch (Exception exception)
            when (exception is ProjectFolderException or IOException or UnauthorizedAccessException)
        {
            _shell.StatusMessage = "Not imported.";
            await _dialogs.ShowBlockingErrorAsync("Cannot import", exception.Message).ConfigureAwait(true);
        }
        finally
        {
            _shell.IsBusy = false;
            _shell.RaiseCommandStates();
        }
    }
}
