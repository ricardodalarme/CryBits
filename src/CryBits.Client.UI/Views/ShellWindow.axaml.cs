using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using CryBits.Client.UI.ViewModels;

namespace CryBits.Client.UI.Views;

/// <summary>
/// The single desktop window. It hosts whichever screen the shell view model exposes.
/// </summary>
/// <remarks>
/// The window holds no state of its own: the view model is injected and set as the data context, and
/// the compiled binding in the XAML resolves the current screen.
/// </remarks>
public sealed partial class ShellWindow : Window
{
    /// <summary>Creates the window for the XAML runtime loader and the previewer.</summary>
    public ShellWindow() => AvaloniaXamlLoader.Load(this);

    /// <summary>Creates the window for one shell view model.</summary>
    /// <param name="viewModel">The shell view model; must not be <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="viewModel"/> is <see langword="null"/>.</exception>
    public ShellWindow(ShellViewModel viewModel)
        : this()
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        DataContext = viewModel;
    }
}
