using CryBits.Client.Dialogues;
using CryBits.Client.Events;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Npcs;
using CryBits.Core.Ids;

namespace CryBits.Client.Tests.Events;

/// <summary>The client event stream carries the dialogue facts decoded from the server.</summary>
public sealed class DialogueEventTests
{
    private static readonly EntityKey Local = new(Guid.Parse("11111111-1111-1111-1111-111111111111"));
    private static readonly ContentId<NpcDefinition> Speaker = new(Guid.Parse("22222222-2222-2222-2222-222222222222"));
    private static readonly ContentId<DialogueDefinition> Dialogue = new(
        Guid.Parse("33333333-3333-3333-3333-333333333333")
    );

    /// <summary>A dialogue-shown event keeps the player, speaker, conversation, node, choices, and tick.</summary>
    [Fact]
    public void Dialogue_shown_event_keeps_its_payload()
    {
        var shown = DialogueShownRaised.Create(
            serverTick: 12,
            entity: Local,
            speaker: Speaker,
            dialogue: Dialogue,
            node: 2,
            choices: 41
        );

        var raised = Assert.IsType<DialogueShownRaised>(shown);
        Assert.Equal(12ul, raised.ServerTick);
        Assert.Equal(Local, raised.Subject);
        Assert.Equal(2, raised.Node);
        Assert.Equal(41, raised.Choices);
        Assert.Equal(Speaker, raised.SpeakerId);
        Assert.Equal(Dialogue, raised.DialogueId);
    }

    /// <summary>A dialogue-closed event names the player and the tick.</summary>
    [Fact]
    public void Dialogue_closed_event_names_the_player_and_tick()
    {
        var closed = DialogueClosedRaised.Create(13, Local);

        Assert.IsType<DialogueClosedRaised>(closed);
        Assert.Equal(13ul, closed.ServerTick);
        Assert.Equal(Local, closed.Subject);
    }

    /// <summary>The stream publishes dialogue events in arrival order.</summary>
    [Fact]
    public void Stream_publishes_dialogue_events_in_order()
    {
        var stream = new ClientEventStream();
        var reader = stream.Subscribe();

        stream.Publish(DialogueShownRaised.Create(1, Local, Speaker, Dialogue, 0, 0));
        stream.Publish(DialogueClosedRaised.Create(2, Local));

        var events = new List<ClientEvent>();
        Assert.Equal(2, reader.Drain(events));
        Assert.Equal(
            [typeof(DialogueShownRaised), typeof(DialogueClosedRaised)],
            events.Select(static item => item.GetType())
        );
    }
}
