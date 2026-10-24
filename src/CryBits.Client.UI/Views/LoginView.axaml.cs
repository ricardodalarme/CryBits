using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Client.UI.Views;

/// <summary>
/// The login screen view.
/// </summary>
/// <remarks>
/// The view is a thin template over <see cref="CryBits.Client.UI.ViewModels.LoginViewModel"/>: compiled
/// bindings only, no code-behind state, and one password box whose bound value the view model clears.
/// </remarks>
public sealed partial class LoginView : UserControl
{
    /// <summary>Creates the view.</summary>
    public LoginView() => AvaloniaXamlLoader.Load(this);
}
