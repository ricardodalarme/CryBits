namespace CryBits.Editor.Panels.Definitions.Screen;

/// <summary>One section across the form, or two side by side.</summary>
internal sealed record FormBlockViewModel(FormSectionViewModel Left, FormSectionViewModel? Right)
{
    public bool IsPair => Right is not null;

    public int LeftSpan => IsPair ? 1 : 2;
}
