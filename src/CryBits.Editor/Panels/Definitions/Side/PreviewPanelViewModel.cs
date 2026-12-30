using Avalonia.Media;
using CryBits.Content.Catalogs;

namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>The definition as the game shows it.</summary>
internal sealed class PreviewPanelViewModel(string title, Func<object, ContentSnapshot, Preview> read)
    : SidePanelViewModel
{
    public string Title => title;

    public IReadOnlyList<PreviewLine> Lines
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    public string? ImagePath
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public IBrush? Swatch
    {
        get;
        private set => SetProperty(ref field, value);
    }

    public override void Refresh(object? definition, ContentSnapshot draft)
    {
        var preview = definition is null ? null : read(definition, draft);
        Lines = preview?.Lines ?? [];
        ImagePath = preview?.ImagePath;
        Swatch = preview?.Swatch;
        IsVisible = preview is not null;
    }
}
