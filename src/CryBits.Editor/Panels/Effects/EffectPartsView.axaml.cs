using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace CryBits.Editor.Panels.Effects;

internal sealed partial class EffectPartsView : UserControl
{
    public EffectPartsView()
    {
        AvaloniaXamlLoader.Load(this);
    }
}
