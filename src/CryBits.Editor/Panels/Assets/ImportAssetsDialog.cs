using CryBits.Content.Pipeline.Folders;
using CryBits.Editor.Ui.Dialogs;

namespace CryBits.Editor.Panels.Assets;

/// <summary>One file to copy in and what it is for.</summary>
/// <param name="File">The file.</param>
/// <param name="Use">What the game uses it for.</param>
public sealed record AssetImport(string File, AssetUse Use);

/// <summary>One chosen file and what the import will do with it.</summary>
/// <param name="File">The file.</param>
/// <param name="Type">Image, sound, or unknown.</param>
/// <param name="Result">What happens to it, in words.</param>
public sealed record ImportFile(string File, string Type, string Result)
{
    /// <summary>The file name.</summary>
    public string Name => Path.GetFileName(File);

    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>Choosing files to import. Images and sounds each get their own use, so neither is refused.</summary>
public sealed class ImportAssetsDialog : EditorDialog<IReadOnlyList<AssetImport>?>
{
    private readonly HashSet<string> _taken;

    /// <summary>Starts an empty list.</summary>
    /// <param name="folder">The folder shown, which suggests what the files are for.</param>
    /// <param name="taken">The files the game already has, relative to <c>assets/</c>.</param>
    public ImportAssetsDialog(string? folder, IEnumerable<string> taken)
    {
        _taken = new HashSet<string>(taken, StringComparer.OrdinalIgnoreCase);
        ImageUse = folder switch
        {
            "Characters" => AssetUse.Character,
            "Icons" => AssetUse.Icon,
            _ => AssetUse.Tiles,
        };
        SoundUse = folder == "Music" ? AssetUse.Music : AssetUse.Sound;
    }

    /// <summary>The chosen files.</summary>
    public IReadOnlyList<ImportFile> Files { get; private set; } = [];

    /// <summary>What an image can be used for.</summary>
    public IReadOnlyList<AssetUse> ImageUses { get; } = [AssetUse.Tiles, AssetUse.Character, AssetUse.Icon];

    /// <summary>What the images are for.</summary>
    public AssetUse ImageUse
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                Describe();
            }
        }
    }

    /// <summary>What a sound can be used for.</summary>
    public IReadOnlyList<AssetUse> SoundUses { get; } = [AssetUse.Sound, AssetUse.Music];

    /// <summary>What the sounds are for.</summary>
    public AssetUse SoundUse
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                Describe();
            }
        }
    }

    /// <summary>Whether an image was chosen.</summary>
    public bool HasImages => Files.Any(static file => file.Type == "Image");

    /// <summary>Whether a sound was chosen.</summary>
    public bool HasSounds => Files.Any(static file => file.Type == "Sound");

    /// <inheritdoc />
    public override bool IsForm => true;

    /// <inheritdoc />
    public override bool CanAccept => HasImages || HasSounds;

    /// <inheritdoc />
    public override IReadOnlyList<AssetImport>? Cancelled => null;

    /// <inheritdoc />
    public override IReadOnlyList<AssetImport> Accepted =>
        [
            .. Files
                .Where(static file => file.Type.Length > 1)
                .Select(file => new AssetImport(file.File, file.Type == "Sound" ? SoundUse : ImageUse)),
        ];

    /// <summary>Adds files to the list.</summary>
    /// <param name="files">The files.</param>
    public void Add(IEnumerable<string> files)
    {
        Files = [.. Files, .. files.Except(Files.Select(static file => file.File)).Select(Entry)];
        OnPropertyChanged(nameof(Files));
        OnPropertyChanged(nameof(HasImages));
        OnPropertyChanged(nameof(HasSounds));
        OnPropertyChanged(nameof(CanAccept));
    }

    // Where a name is taken depends on the use, so changing it describes every file again.
    private void Describe()
    {
        Files = [.. Files.Select(file => Entry(file.File))];
        OnPropertyChanged(nameof(Files));
    }

    private ImportFile Entry(string file)
    {
        var type = Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".png" or ".jpg" or ".jpeg" => "Image",
            ".wav" or ".ogg" => "Sound",
            _ => "–",
        };
        var result =
            type.Length == 1 ? "Not supported"
            : _taken.Contains(
                $"{ProjectFolder.DirectoryFor(type == "Sound" ? SoundUse : ImageUse)}/{Path.GetFileName(file)}"
            )
                ? "New copy, the name is taken"
            : "New";
        return new ImportFile(file, type, result);
    }
}
