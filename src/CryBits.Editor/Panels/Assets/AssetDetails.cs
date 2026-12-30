using System.Globalization;
using Avalonia.Media;
using CryBits.Content.Assets;
using CryBits.Editor.Audio;
using CryBits.Editor.Panels.Usage;
using CryBits.Editor.Rendering;
using CryBits.Editor.Ui.Controls;

namespace CryBits.Editor.Panels.Assets;

/// <summary>What the right side says about the chosen file.</summary>
public sealed class AssetDetails : ViewModelBase
{
    private readonly EditorAssetImageSource _images;
    private readonly PictureCache _pictures;

    internal AssetDetails(EditorAssetImageSource images, PictureCache pictures, IAudioOutput audio)
    {
        Player = new AssetPlayer(audio);
        _images = images;
        _pictures = pictures;
    }

    /// <summary>Plays it, when it is a sound.</summary>
    public AssetPlayer Player { get; }

    /// <summary>The documents that use it.</summary>
    public AssetUsageList Used { get; } = new();

    /// <summary>Whether a file is chosen.</summary>
    public bool HasFile => Name.Length > 0;

    /// <summary>The picture, when it is one.</summary>
    public IImage? Preview { get; private set; }

    /// <summary>The file name.</summary>
    public string Name { get; private set; } = string.Empty;

    /// <summary>What kind of file it is.</summary>
    public string Type { get; private set; } = string.Empty;

    /// <summary>The picture size in pixels, when it is one.</summary>
    public string Size { get; private set; } = string.Empty;

    /// <summary>The size of the file.</summary>
    public string OnDisk { get; private set; } = string.Empty;

    /// <summary>When the file was last written.</summary>
    public string Changed { get; private set; } = string.Empty;

    /// <summary>Where it is below <c>assets/</c>.</summary>
    public string Path { get; private set; } = string.Empty;

    /// <summary>The identity content refers to.</summary>
    public string Id { get; private set; } = string.Empty;

    internal void Show(AssetRow? row, AssetDescriptor? asset)
    {
        var file = row is null ? null : _images.LocalFileOf(row.Id);
        var info = file is not null && File.Exists(file) ? new FileInfo(file) : null;
        Preview = row is { IsSound: false } ? _pictures.Get(file) : null;
        Name = row?.Name ?? string.Empty;
        Type = row is null
            ? string.Empty
            : $"{System.IO.Path.GetExtension(row.Path).TrimStart('.').ToUpperInvariant()} {Describe(row.Kind)}";
        Size = asset is { Width: > 0 } ? FormattableString.Invariant($"{asset.Width} × {asset.Height} px") : "—";
        OnDisk = info is null ? "—" : Bytes(info.Length);
        Changed = info?.LastWriteTime.ToString("d MMM yyyy", CultureInfo.InvariantCulture) ?? "—";
        Path = row?.Path ?? string.Empty;
        Id = row?.Id.Value.ToString("D") ?? string.Empty;
        Used.Show(row?.Id);
        Player.Show(row is { IsSound: true } && info is not null ? file : null);
        OnPropertyChanged(string.Empty);
    }

    private static string Describe(AssetKind kind) =>
        kind switch
        {
            AssetKind.Sound => "sound",
            AssetKind.Music => "music",
            AssetKind.SpriteSheet => "character sheet",
            _ => "image",
        };

    private static string Bytes(long length) =>
        length switch
        {
            < 1024 => FormattableString.Invariant($"{length} B"),
            < 1024 * 1024 => FormattableString.Invariant($"{length / 1024d:0.#} KB"),
            _ => FormattableString.Invariant($"{length / (1024d * 1024):0.#} MB"),
        };
}
