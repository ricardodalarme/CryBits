namespace CryBits.Editor.Panels.Definitions.Fields;

internal sealed class TextFieldViewModel : FieldViewModel
{
    private string _shown = string.Empty;

    public TextFieldViewModel(FieldBinding binding)
        : base(binding)
    {
        CommitCommand = new RelayCommand(Flush);
    }

    public string Text
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    public RelayCommand CommitCommand { get; }

    public override void Flush()
    {
        if (!string.Equals(Text, _shown, StringComparison.Ordinal))
        {
            Commit(Text);
        }
    }

    private void Commit(string text)
    {
        Write(text);
        if (Error is null)
        {
            _shown = text;
        }
    }

    protected override void Show(object? value)
    {
        _shown = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
        Text = _shown;
    }
}
