using CryBits.Client.Chat;
using CryBits.Client.Events;
using CryBits.Client.Screens;
using CryBits.Gameplay.Shared.Gathering;

namespace CryBits.Client.Crafting;

/// <summary>Says in words what gathering gave.</summary>
public sealed class GatheringState(ScreenContext context) : ScreenPart(context)
{
    /// <summary>What the server says is being gathered; empty when nothing is.</summary>
    public GatheringJob Job => Context.Self?.Get<GatheringJob>() ?? default;

    /// <inheritdoc />
    public override void OnEvent(in ClientEvent raised)
    {
        if (raised is not GatheredRaised gathered || gathered.Subject != Context.Player.Key)
        {
            return;
        }

        Context
            .State<ChatLog>()
            .Add(
                Context.Content.Definitions.Items.TryGet(gathered.ItemId, out var item)
                    ? Context.Texts.Format(
                        "ui.gathering.got",
                        "You got {0} x{1}.",
                        Context.Texts.Text(item.Name),
                        gathered.Amount
                    )
                    : Context.Texts.Local("ui.gathering.nothing", "You found nothing this time.")
            );
    }
}
