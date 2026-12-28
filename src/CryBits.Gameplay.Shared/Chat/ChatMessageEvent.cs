using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Chat;

/// <summary>
/// A fact: an entity sent a chat message.
/// </summary>
/// <remarks>
/// The text is the filtered, bounded form the server accepted, so every client renders the same bytes.
/// The sender handle identifies the author inside the zone; a client that needs the durable identity
/// resolves it from the spawn record. <see cref="Target"/> is the durable identity of the recipient for
/// <see cref="ChatChannel.Private"/>, resolved by the simulation from the request's recipient name, and is
/// <see cref="EntityKey.Empty"/> for every other channel. Carrying the resolved key rather than the
/// client-supplied name lets the session layer route the fact without re-scanning the zone by name, and it
/// cannot disagree with the audience the system validated.
/// </remarks>
/// <param name="Sender">The zone-local handle of the sender.</param>
/// <param name="Channel">The channel the message was sent on.</param>
/// <param name="Message">The accepted message text.</param>
/// <param name="Tick">The tick at which the message was sent.</param>
/// <param name="Target">
/// The one player this fact is for: a private message's recipient, a party or trade member, or who a notice is
/// about. Otherwise empty.
/// </param>
/// <param name="Command">The command word of the channel written to, or empty.</param>
/// <param name="From">The durable identity of the writer, or empty for the server and characters.</param>
/// <param name="FromName">The writer's name, for readers who do not see them.</param>
/// <param name="ToName">The recipient's name of a private message.</param>
public readonly record struct ChatMessageEvent(
    EntityHandle Sender,
    ChatChannel Channel,
    FixedString256 Message,
    Tick Tick,
    EntityKey Target = default,
    FixedString64 Command = default,
    EntityKey From = default,
    FixedString64 FromName = default,
    FixedString64 ToName = default
)
{
    /// <summary>Returns <see langword="true"/> when the fact addresses one specific recipient.</summary>
    public bool HasTarget => !Target.IsEmpty;

    /// <summary>
    /// Whether the line also reaches players in other zones: every channel that is not about a place. A host
    /// offers such a fact to them with no <see cref="Sender"/>.
    /// </summary>
    public bool CrossesZones =>
        Channel is ChatChannel.Global or ChatChannel.Party or ChatChannel.Trade or ChatChannel.Private
        || (Channel == ChatChannel.System && HasTarget);
}
