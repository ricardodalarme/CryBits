using CryBits.Content;
using CryBits.Contracts.Modules;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;

namespace CryBits.Editor.Folders;

/// <summary>
/// A game kept as a folder of JSON files and assets, opened for editing.
/// </summary>
/// <remarks>
/// This is the editor's narrow façade over
/// <see cref="CryBits.Content.Pipeline.Folders.ProjectFolder"/>: the folder format lives in the
/// content pipeline so the command line and MCP content tools read, write, and check the same files
/// as the editor. The editor keeps its own exception type and <see cref="AssetUse"/> values.
/// </remarks>
public sealed class ProjectFolder
{
    private readonly CryBits.Content.Pipeline.Folders.ProjectFolder _inner;

    private ProjectFolder(CryBits.Content.Pipeline.Folders.ProjectFolder inner) => _inner = inner;

    /// <summary>The absolute folder path.</summary>
    public string Path => _inner.Path;

    /// <summary>The content as last opened or saved.</summary>
    public ContentSnapshot Snapshot => _inner.Snapshot;

    /// <summary>The effect registry used to compile, read, validate, and write this project.</summary>
    public EffectRegistry Effects => _inner.Effects;

    /// <summary>Opens a project folder.</summary>
    /// <param name="path">The project folder path.</param>
    /// <exception cref="ProjectFolderException">The folder has problems that stop it from loading.</exception>
    public static ProjectFolder Open(string path) => Open(path, null);

    /// <summary>Opens a project folder with an effect registry.</summary>
    /// <param name="path">The project folder path.</param>
    /// <param name="effects">
    /// The effect registry that recognizes custom effects, or <see langword="null"/> for the built-ins plus
    /// those of the project's <c>modules/*.dll</c>. Those assemblies run with full trust.
    /// </param>
    /// <exception cref="ProjectFolderException">The folder has problems that stop it from loading.</exception>
    public static ProjectFolder Open(string path, EffectRegistry? effects)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = System.IO.Path.GetFullPath(path);
        EffectRegistry registry;
        IReadOnlyList<Type> moduleDefinitionTypes;
        try
        {
            registry = effects ?? ModuleFolder.LoadEffects(fullPath);
            moduleDefinitionTypes = ModuleFolder.LoadDefinitionTypes(fullPath);
        }
        catch (ModuleException exception)
        {
            throw new ProjectFolderException(exception.Message, exception);
        }

        try
        {
            return new ProjectFolder(
                CryBits.Content.Pipeline.Folders.ProjectFolder.Open(path, registry, moduleDefinitionTypes));
        }
        catch (CryBits.Content.Pipeline.Folders.ProjectFolderException exception)
        {
            throw new ProjectFolderException(exception.Message, exception);
        }
    }

    /// <summary>Writes a starter game into a new or empty folder and opens it.</summary>
    /// <param name="path">The project folder path.</param>
    /// <exception cref="ProjectFolderException">The folder already has files in it.</exception>
    public static ProjectFolder Create(string path) => Create(path, null);

    /// <summary>Writes a starter game into a new or empty folder and opens it with an effect registry.</summary>
    /// <param name="path">The project folder path.</param>
    /// <param name="effects">The effect registry that recognizes custom effects, or <see langword="null"/> for built-ins.</param>
    /// <exception cref="ProjectFolderException">The folder already has files in it.</exception>
    public static ProjectFolder Create(string path, EffectRegistry? effects)
    {
        try
        {
            return new ProjectFolder(CryBits.Content.Pipeline.Folders.ProjectFolder.Create(path, effects));
        }
        catch (CryBits.Content.Pipeline.Folders.ProjectFolderException exception)
        {
            throw new ProjectFolderException(exception.Message, exception);
        }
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
        try
        {
            return _inner.Save(draft, overwriteExternalChanges);
        }
        catch (CryBits.Content.Pipeline.Folders.ProjectFolderChangedException exception)
        {
            throw new ProjectFolderChangedException(exception.Files);
        }
        catch (CryBits.Content.Pipeline.Folders.ProjectFolderException exception)
        {
            throw new ProjectFolderException(exception.Message, exception);
        }
    }

    /// <summary>
    /// Copies an image or sound into <c>assets/</c> and lists it in <c>assets.json</c>. The file is written
    /// at once, without waiting for a save.
    /// </summary>
    /// <param name="source">The file to import.</param>
    /// <param name="use">What the file is for.</param>
    /// <returns>The assets of the game, the new one included.</returns>
    /// <exception cref="ProjectFolderException">
    /// The file is not a kind the game can use, or <c>assets.json</c> changed outside the editor. The folder
    /// is left as it was.
    /// </exception>
    public AssetCatalog Import(string source, AssetUse use)
    {
        var mapped = use switch
        {
            AssetUse.Tiles => CryBits.Content.Pipeline.Folders.AssetUse.Tiles,
            AssetUse.Character => CryBits.Content.Pipeline.Folders.AssetUse.Character,
            AssetUse.Icon => CryBits.Content.Pipeline.Folders.AssetUse.Icon,
            AssetUse.Sound => CryBits.Content.Pipeline.Folders.AssetUse.Sound,
            AssetUse.Music => CryBits.Content.Pipeline.Folders.AssetUse.Music,
            _ => throw new ArgumentOutOfRangeException(nameof(use), use, "Unknown asset use."),
        };
        try
        {
            return _inner.Import(source, mapped);
        }
        catch (CryBits.Content.Pipeline.Folders.ProjectFolderException exception)
        {
            throw new ProjectFolderException(exception.Message, exception);
        }
    }

    /// <summary>
    /// Adds the transparent image that unpainted map cells show, unless the game has it. Like an import,
    /// it is written at once.
    /// </summary>
    /// <returns>The assets of the game.</returns>
    public AssetCatalog EnsureBlankTile()
    {
        try
        {
            return _inner.EnsureBlankTile();
        }
        catch (CryBits.Content.Pipeline.Folders.ProjectFolderException exception)
        {
            throw new ProjectFolderException(exception.Message, exception);
        }
    }

    /// <summary>
    /// Takes a file out of <c>assets.json</c> and deletes it. Like an import, this happens at once.
    /// </summary>
    /// <param name="id">The asset identity to remove.</param>
    /// <returns>The remaining assets of the game.</returns>
    /// <exception cref="ProjectFolderException">The game still uses the file.</exception>
    public AssetCatalog Remove(AssetId id)
    {
        try
        {
            return _inner.Remove(id);
        }
        catch (CryBits.Content.Pipeline.Folders.ProjectFolderException exception)
        {
            throw new ProjectFolderException(exception.Message, exception);
        }
    }
}
