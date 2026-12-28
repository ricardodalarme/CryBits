using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Chat;

/// <summary>A <see cref="ChatMessageEvent"/> as clients receive it.</summary>
/// <param name="Sender">Who wrote it, when the reader sees them.</param>
/// <param name="Channel">Who hears it.</param>
/// <param name="Message">The accepted text; see <see cref="ChatText"/> for what it can hold.</param>
/// <param name="Tick">When.</param>
/// <param name="Command">The command word of the channel written to, or empty.</param>
/// <param name="From">The durable identity of the writer, or empty for the server and characters.</param>
/// <param name="FromName">The writer's name.</param>
/// <param name="ToName">The recipient's name of a private message.</param>
[Event("rpg.chat_message")]
public readonly partial record struct ChatLine(
    EntityHandle Sender,
    ChatChannel Channel,
    string Message,
    Tick Tick,
    string Command,
    EntityKey From,
    string FromName,
    string ToName
);
