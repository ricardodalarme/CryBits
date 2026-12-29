using CryBits.Client.Interface;
using CryBits.Client.Screens;
using CryBits.Gameplay.Shared.Spells;

namespace CryBits.Client.Spells;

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
        bindings.Values["casting.label"] = Label;
        bindings.Percents["casting.percent"] = Percent;
    }

    private string Label()
    {
        if (Context.Content.Definitions.Spells.TryGet(Casting.Spell, out var spell))
        {
            return Context.Texts.Format(
                spell.MoveWhileCasting ? "ui.casting.label" : "ui.casting.label_still",
                spell.MoveWhileCasting ? "{0}" : "{0} - moving cancels",
                Context.Texts.Text(spell.Name)
            );
        }

        return string.Empty;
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
        var (start, finish) = (casting.StartTick, casting.FinishTick);
        return start > 0 && finish > start
            ? Math.Clamp(((long)Context.World.LastServerTick - start) * 100.0 / (finish - start), 0, 100)
            : 0;
    }
}
