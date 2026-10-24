using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using CryBits.Client.UI.ViewModels;

namespace CryBits.Client.UI.Views;

/// <summary>
/// The game screen view: viewport placeholder, HUD, chat, toasts, connection overlay, and modals.
/// </summary>
/// <remarks>
/// <para>
/// The view owns keyboard plumbing only. Enter in the chat box invokes the chat command; every other
/// action is a compiled binding to a command. The HUD is a <c>HudControl</c> bound to the typed binder and
/// the typed view state, so no element is addressed by name from code-behind.
/// </para>
/// <para>
/// The game viewport is a placeholder in this package. W8-H replaces the host implementation behind
/// <c>IGameViewportHost</c>; the view does not know whether a native surface exists.
/// </para>
/// </remarks>
public sealed partial class GameView : UserControl
{
    /// <summary>Creates the view.</summary>
    public GameView()
    {
        AvaloniaXamlLoader.Load(this);
        AddHandler(KeyDownEvent, OnTunnelKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnTunnelKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DataContext is not GameViewModel viewModel)
        {
            return;
        }

        if (this.FindControl<TextBox>("ChatInput") is not { IsFocused: true })
        {
            return;
        }

        if (viewModel.SendChatCommand.CanExecute(null))
        {
            viewModel.SendChatCommand.Execute(null);
        }

        e.Handled = true;
    }
}
