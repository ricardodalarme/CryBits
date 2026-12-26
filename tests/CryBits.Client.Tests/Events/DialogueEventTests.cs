using CryBits.Core.Time;
using CryBits.Contracts.Modules.Wire;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Contracts.Common;
using CryBits.Testing;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Gameplay.Shared.Party;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Client.Events;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Networking.Messages;

namespace CryBits.Client.Tests.Events;

/// <summary>The client event stream carries the dialogue facts decoded from the server.</summary>
public sealed class DialogueEventTests
{
    private static readonly EntityKey Local = new(Guid.Parse("11111111-1111-1111-1111-111111111111"));
    private static readonly ContentId<NpcDefinition> Speaker =
        new(Guid.Parse("22222222-2222-2222-2222-222222222222"));
    private static readonly ContentId<DialogueDefinition> Dialogue =
        new(Guid.Parse("33333333-3333-3333-3333-333333333333"));

    /// <summary>A dialogue-shown event keeps the player, speaker, conversation, node, choices, and tick.</summary>
    [Fact]
    public void Dialogue_shown_event_keeps_its_payload()
    {
        var shown = ClientEvent.DialogueShown(
            serverTick: 12,
            entity: Local,
            speaker: Speaker,
            dialogue: Dialogue,
            node: 2,
            choices: 41);

        Assert.Equal(ClientEventKind.DialogueShown, shown.Kind);
        Assert.Equal(12ul, shown.ServerTick);
        Assert.Equal(Local, shown.Subject);
        Assert.Equal(2, shown.Amount);
        Assert.Equal(41, shown.Detail);
        Assert.Equal(Speaker, shown.SpeakerId);
        Assert.Equal(Dialogue, shown.DialogueId);
    }

    /// <summary>A dialogue-closed event names the player and the tick.</summary>
    [Fact]
    public void Dialogue_closed_event_names_the_player_and_tick()
    {
        var closed = ClientEvent.DialogueClosed(13, Local);

        Assert.Equal(ClientEventKind.DialogueClosed, closed.Kind);
        Assert.Equal(13ul, closed.ServerTick);
        Assert.Equal(Local, closed.Subject);
    }

    /// <summary>The stream publishes dialogue events in arrival order.</summary>
    [Fact]
    public void Stream_publishes_dialogue_events_in_order()
    {
        var stream = new ClientEventStream();
        ClientEventReader reader = stream.Subscribe();

        stream.Publish(ClientEvent.DialogueShown(1, Local, Speaker, Dialogue, 0, 0));
        stream.Publish(ClientEvent.DialogueClosed(2, Local));

        var events = new List<ClientEvent>();
        Assert.Equal(2, reader.Drain(events));
        Assert.Equal(
            [ClientEventKind.DialogueShown, ClientEventKind.DialogueClosed],
            events.Select(static item => item.Kind));
    }
}
