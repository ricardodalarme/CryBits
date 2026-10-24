using CryBits.Client.UI.Composition;

namespace CryBits.Client.UI.ViewModels;

/// <summary>
/// The window-level view model: it owns the current screen and is the navigation service the screens call.
/// </summary>
/// <remarks>
/// The shell is intentionally thin. It creates a screen through <see cref="IScreenFactory"/>, exposes it as
/// <see cref="Current"/>, and lets the application data template resolve the view. It holds no session
/// state, no catalog, and no timer.
/// </remarks>
public sealed class ShellViewModel : ViewModelBase, IScreenNavigator
{
    private readonly IScreenFactory _factory;
    private readonly ClientUiOptions _options;
    private ViewModelBase? _current;

    /// <summary>Creates the shell and shows the login screen.</summary>
    /// <param name="factory">The screen factory.</param>
    /// <param name="options">The UI options.</param>
    /// <exception cref="ArgumentNullException">A dependency is <see langword="null"/>.</exception>
    public ShellViewModel(IScreenFactory factory, ClientUiOptions options)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(options);

        _factory = factory;
        _options = options;
        _current = _factory.CreateLogin(this);
    }

    /// <summary>The application name shown in the window title.</summary>
    public string Title => _options.ApplicationName;

    /// <summary>The screen currently displayed.</summary>
    public ViewModelBase? Current
    {
        get => _current;
        private set => SetProperty(ref _current, value);
    }

    /// <inheritdoc />
    public Task ShowLoginAsync()
    {
        Current = _factory.CreateLogin(this);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task ShowCharacterSelectAsync()
    {
        CharacterSelectViewModel screen = _factory.CreateCharacterSelect(this);
        Current = screen;
        await screen.LoadAsync().ConfigureAwait(true);
    }

    /// <inheritdoc />
    public Task ShowGameAsync()
    {
        Current = _factory.CreateGame(this);
        return Task.CompletedTask;
    }
}
