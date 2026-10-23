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
/// resolves it from the spawn record.
/// </remarks>
/// <param name="Sender">The zone-local handle of the sender.</param>
/// <param name="Channel">The channel the message was sent on.</param>
/// <param name="Message">The accepted message text.</param>
/// <param name="Tick">The tick at which the message was sent.</param>
public readonly record struct ChatMessageEvent(
    EntityHandle Sender,
    ChatChannel Channel,
    FixedString256 Message,
    Tick Tick);
