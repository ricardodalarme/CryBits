namespace CryBits.Editor.Panels.Definitions.Fields;

internal sealed class FlagItemViewModel(string name, string label, ulong bits, Action changed) : ViewModelBase
{
    private bool _checked;

    public string Name => name;

    public string Label => label;

    public ulong Bits => bits;

    public bool IsChecked
    {
        get => _checked;
        set
        {
            if (SetProperty(ref _checked, value))
            {
                changed();
            }
        }
    }

    public void Show(ulong value)
    {
        _checked = (value & bits) == bits;
        OnPropertyChanged(nameof(IsChecked));
    }
}
