using System.Globalization;
using CryBits.Client.Events;
using CryBits.Client.Input;
using CryBits.Client.Interface;
using CryBits.Client.Screens;

namespace Mining.Client;

/// <summary>What the buyer of a mining pick has found this run.</summary>
public sealed class MiningState
{
    /// <summary>How many ore nodes the player mined this run.</summary>
    public int Mined { get; set; }
}

/// <summary>A small window of the mining module, opened with its own rebindable key.</summary>
public sealed class MiningWindow(ScreenContext context) : ClientWindow(context)
{
    /// <inheritdoc />
    public override WindowKind Kind => WindowKind.Panel;

    /// <inheritdoc />
    public override InputAction ToggleAction => new("mygame.mining_window");

    private MiningState State => Context.State<MiningState>();

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Flags["mygame.mining.open"] = () => IsOpen;
        bindings.Values["mygame.mining.count"] = () => State.Mined.ToString(CultureInfo.InvariantCulture);
        bindings.Values["mygame.mining.title"] = () => "Mining";
    }

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        if (raised is OreMined)
        {
            State.Mined++;
            Context.Changed();
        }
    }
}
