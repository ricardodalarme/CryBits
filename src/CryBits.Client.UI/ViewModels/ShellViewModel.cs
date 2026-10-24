namespace CryBits.Client.UI.ViewModels;

/// <summary>
/// The window-level view model: it owns navigation between the top-level screens.
/// </summary>
/// <remarks>
/// The shell is intentionally thin. It exposes the current screen as a view model and lets the
/// navigation service replace it; the visual tree resolves the view through a compiled data template.
/// </remarks>
public sealed class ShellViewModel : ViewModelBase
{
    private ViewModelBase? _current;

    /// <summary>Creates the shell with no active screen.</summary>
    public ShellViewModel()
    {
    }

    /// <summary>The screen currently displayed, or <see langword="null"/> before navigation.</summary>
    public ViewModelBase? Current
    {
        get => _current;
        private set => SetProperty(ref _current, value);
    }
}
