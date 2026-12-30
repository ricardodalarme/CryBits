namespace CryBits.Editor.Panels.Localization;

/// <summary>The form for a new key.</summary>
public sealed class NewEntryViewModel : ViewModelBase
{
    internal NewEntryViewModel()
    {
        ToggleCommand = new RelayCommand(() => IsOpen = !IsOpen);
    }

    /// <summary>Whether the form is shown.</summary>
    public bool IsOpen
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>The typed key.</summary>
    public string Key
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>The typed text.</summary>
    public string Value
    {
        get;
        set => SetProperty(ref field, value ?? string.Empty);
    } = string.Empty;

    /// <summary>Shows or hides the form.</summary>
    public RelayCommand ToggleCommand { get; }

    internal void Clear()
    {
        Key = string.Empty;
        Value = string.Empty;
        IsOpen = false;
    }
}
