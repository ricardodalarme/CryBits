using CryBits.Client.Interface;
using CryBits.Client.Screens;
using CryBits.Gameplay.Shared.Gathering;
using CryBits.Gameplay.Shared.Spells;

namespace CryBits.Client.Spells;

/// <summary>Shows the player's cast while it is being prepared, and what they are gathering.</summary>
public sealed class CastBarWindow(ScreenContext context) : ClientWindow(context)
{
    private Casting _shown;
    private GatheringJob _gathered;
    private ulong _tick;

    private Casting Casting => Context.Self?.Get<Casting>() ?? default;

    private GatheringJob Gathering => Context.Self?.Get<GatheringJob>() ?? default;

    /// <inheritdoc />
    public override bool IsOpen
    {
        get => Casting.IsCasting || Gathering is { IsWorking: true, StartTick: not 0 };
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

        return Context.Content.Definitions.GatheringSpots.TryGet(Gathering.Spot, out var spot)
            ? Context.Texts.Format("ui.casting.label_still", "{0} - moving cancels", Context.Texts.Text(spot.Name))
            : string.Empty;
    }

    /// <inheritdoc />
    public override void Update()
    {
        var casting = Casting;
        var gathering = Gathering;
        var tick = casting.IsCasting || gathering.IsWorking ? Context.World.LastServerTick : 0;
        if (casting.Equals(_shown) && gathering.Equals(_gathered) && tick == _tick)
        {
            return;
        }

        _shown = casting;
        _gathered = gathering;
        _tick = tick;
        Context.Changed();
    }

    private double Percent()
    {
        var casting = Casting;
        var gathering = Gathering;
        var (start, finish) = casting.IsCasting
            ? (casting.StartTick, casting.FinishTick)
            : (gathering.StartTick, gathering.FinishTick);
        return start > 0 && finish > start
            ? Math.Clamp(((long)Context.World.LastServerTick - start) * 100.0 / (finish - start), 0, 100)
            : 0;
    }
}
