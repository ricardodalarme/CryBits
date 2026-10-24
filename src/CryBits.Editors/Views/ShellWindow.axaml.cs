using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using CryBits.Editors.ViewModels;

namespace CryBits.Editors.Views;

/// <summary>
/// The single editor window. It hosts the navigation, the selected module, and the diagnostics panel.
/// </summary>
/// <remarks>
/// The window holds no state of its own: the view model is injected and set as the data context, and
/// the compiled bindings in the XAML resolve the shell surface.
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
