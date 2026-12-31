namespace CryBits.Editor.Panels.Definitions.Forms;

internal sealed class FlagFieldViewModel(FieldBinding binding) : FieldViewModel(binding)
{
    private bool _value;

    public bool IsChecked
    {
        get => _value;
        set
        {
            if (SetProperty(ref _value, value))
            {
                Write(value);
            }
        }
    }

    protected override void Show(object? value)
    {
        _value = value is true;
        OnPropertyChanged(nameof(IsChecked));
    }
}
