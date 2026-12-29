using CryBits.Client.Events;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Npcs;
using CryBits.Core.Ids;

namespace CryBits.Client.Dialogues;

/// <summary>A dialogue node is shown to the local player.</summary>
public sealed record DialogueShownRaised : ClientEvent
{
    /// <summary>Creates a dialogue-shown event.</summary>
    /// <param name="serverTick">The authoritative tick.</param>
    /// <param name="entity">The player the dialogue is shown to.</param>
    /// <param name="speaker">The NPC that speaks.</param>
    /// <param name="dialogue">The conversation, or empty for a single line.</param>
    /// <param name="node">The node index.</param>
    /// <param name="choices">The offered-choices bitmask.</param>
    /// <returns>The event.</returns>
    public static DialogueShownRaised Create(
        ulong serverTick,
        EntityKey entity,
        ContentId<NpcDefinition> speaker,
        ContentId<DialogueDefinition> dialogue,
        int node,
        int choices
    ) =>
        new()
        {
            ServerTick = serverTick,
            Subject = entity,
            Node = node,
            Choices = choices,
            SpeakerId = speaker,
            DialogueId = dialogue,
        };

    /// <summary>The speaker NPC.</summary>
    public ContentId<NpcDefinition> SpeakerId { get; init; }

    /// <summary>The conversation, or empty for a single line.</summary>
    public ContentId<DialogueDefinition> DialogueId { get; init; }

    /// <summary>The node index.</summary>
    public int Node { get; init; }

    /// <summary>The offered-choices bitmask.</summary>
    public int Choices { get; init; }
}
