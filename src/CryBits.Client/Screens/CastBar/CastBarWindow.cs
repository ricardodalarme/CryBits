using CryBits.Contracts.Spells;
using CryBits.Client.Interface;
using CryBits.Contracts.Components;

namespace CryBits.Client.Screens.CastBar;

/// <summary>Shows the player's cast while it is being prepared.</summary>
public sealed class CastBarWindow(ScreenContext context) : ClientWindow(context)
{
    private Casting _shown;
    private ulong _tick;

    private Casting Casting => Context.Self?.Get<Casting>() ?? default;

    /// <inheritdoc />
    public override bool IsOpen
    {
        get => Casting.IsCasting;
        set { }
    }

    /// <inheritdoc />
    public override void Bind(InterfaceBindings bindings)
    {
        bindings.Flags["casting.visible"] = () => IsOpen;
        bindings.Values["casting.label"] = () => Context.Content.Definitions.Spells.TryGet(Casting.Spell, out var spell)
            ? Context.Texts.Format(
                spell.MoveWhileCasting ? "ui.casting.label" : "ui.casting.label_still",
                spell.MoveWhileCasting ? "{0}" : "{0} - moving cancels",
                Context.Texts.Text(spell.Name))
            : string.Empty;
        bindings.Percents["casting.percent"] = Percent;
    }

    /// <inheritdoc />
    public override void Update()
    {
        var casting = Casting;
        var tick = casting.IsCasting ? Context.World.LastServerTick : 0;
        if (casting.Equals(_shown) && tick == _tick)
        {
            return;
        }

        _shown = casting;
        _tick = tick;
        Context.Changed();
    }

    private double Percent()
    {
        var casting = Casting;
        var length = casting.FinishTick - casting.StartTick;
        return casting.IsCasting && length > 0
            ? Math.Clamp(((long)Context.World.LastServerTick - casting.StartTick) * 100.0 / length, 0, 100)
            : 0;
    }
}
