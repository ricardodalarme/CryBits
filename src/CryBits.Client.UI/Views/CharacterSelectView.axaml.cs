using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Client.UI.Views;

/// <summary>
/// The character select screen view.
/// </summary>
/// <remarks>
/// The delete confirmation is part of the same screen and is driven by the view model's pending-deletion
/// state, so a cancel restores the list without any view-local state.
/// </remarks>
public sealed partial class CharacterSelectView : UserControl
{
    /// <summary>Creates the view.</summary>
    public CharacterSelectView() => AvaloniaXamlLoader.Load(this);
}
