using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Screens;

namespace CryBits.Client.Trade;

/// <summary>
/// The question another player's invite asks. It does not take the keyboard, so it never interrupts a fight.
/// </summary>
/// <param name="context">What every window can see.</param>
public sealed class TradeRequestWindow(ScreenContext context) : ClientWindow(context)
{
    private ClientTradeState Trade => Context.State<ClientTradeState>();

    /// <inheritdoc />
    public override bool IsOpen
    {
        get => Trade.IsAsked;
        set
        {
            if (!value && Trade.IsAsked)
            {
                _ = Trade.Cancel();
            }
        }
    }

    /// <inheritdoc />
    public override void ReadWorldKeys(ScreenKeys keys)
    {
        if (keys.WasPressed(InputAction.Trade) && Trade.IsAsked)
        {
            _ = Trade.Accept();
        }
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Flags["window.trade_request"] = () => IsOpen;
        bindings.Values["trade_request.text"] = () =>
            IsOpen
                ? Context.Texts.Format(
                    "ui.trade.invited",
                    "{0} wants to trade.",
                    Context.State<PlayerNames>().Name(Trade.Partner)
                )
                : string.Empty;
        bindings.Values["trade_request.accept"] = () => Context.Texts.Local("ui.trade.accept", "Accept (T)");
        bindings.Values["trade_request.decline"] = () => Context.Texts.Local("ui.trade.decline", "Decline");
        bindings.Actions["rpg.trade_accept"] = () => _ = Trade.Accept();
        bindings.Actions["rpg.trade_decline"] = () => _ = Trade.Cancel();
    }
}
