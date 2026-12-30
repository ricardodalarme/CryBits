namespace CryBits.Editor.Panels.Definitions.Fields;

/// <summary>A colour, held as its hex text.</summary>
internal sealed class ColorFieldViewModel(FieldBinding binding) : FieldViewModel(binding)
{
    private string _shown = string.Empty;

    public string Text
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? string.Empty) && field != _shown)
            {
                Write(field);
                if (Error is null)
                {
                    _shown = field;
                }
            }
        }
    } = string.Empty;

    /// <summary>Whether transparency is offered; a value that already has some keeps it.</summary>
    public bool IsAlphaEnabled
    {
        get;
        private set => SetProperty(ref field, value);
    }

    protected override void Show(object? value)
    {
        _shown = Written(value as string ?? string.Empty);
        IsAlphaEnabled = Binding.ColorAlpha == true || _shown.TrimStart('#').Length == 8;
        Text = _shown;
    }

    // As the colour field writes it, so that showing a value never reads as a change.
    private static string Written(string hex)
    {
        var upper = hex.ToUpperInvariant();
        return upper.Length == 9 && upper.EndsWith("FF", StringComparison.Ordinal) ? upper[..7] : upper;
    }
}
