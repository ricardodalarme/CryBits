using CryBits.Content.Catalogs;

namespace CryBits.Editor.Panels.Definitions.Side;

/// <summary>Results calculated from the definition.</summary>
internal sealed class FactsPanelViewModel(
    string title,
    Func<object, ContentSnapshot, IReadOnlyList<Fact>> read,
    string? note = null
) : SidePanelViewModel
{
    public string Title => title;

    public string? Note => note;

    public IReadOnlyList<Fact> Facts
    {
        get;
        private set => SetProperty(ref field, value);
    } = [];

    public override void Refresh(object? definition, ContentSnapshot draft)
    {
        Facts = definition is null ? [] : read(definition, draft);
        IsVisible = Facts.Count > 0;
    }
}
