using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editors.Views;

/// <summary>
/// The Publish module view.
/// </summary>
public sealed partial class PublishModuleView : UserControl
{
    /// <summary>Creates the view.</summary>
    public PublishModuleView() => AvaloniaXamlLoader.Load(this);
}
