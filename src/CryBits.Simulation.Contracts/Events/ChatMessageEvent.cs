using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Contracts.Commands;

namespace CryBits.Simulation.Contracts.Events;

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
/// <param name="Target">The durable identity of a private message's recipient, otherwise empty.</param>
public readonly record struct ChatMessageEvent(
    EntityHandle Sender,
    ChatChannel Channel,
    FixedString256 Message,
    Tick Tick,
    EntityKey Target = default)
{
    /// <summary>Returns <see langword="true"/> when the fact addresses one specific recipient.</summary>
    public bool HasTarget => !Target.IsEmpty;
}
