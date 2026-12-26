using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using CryBits.Core.Time;

namespace CryBits.Gameplay.Shared.Chat;

/// <summary>A <see cref="ChatMessageEvent"/> as clients receive it.</summary>
/// <param name="Sender">Who wrote it.</param>
/// <param name="Channel">Where it was written.</param>
/// <param name="Message">The accepted text.</param>
/// <param name="Tick">When.</param>
[Event("rpg.chat_message")]
public readonly partial record struct ChatLine(EntityHandle Sender, ChatChannel Channel, string Message, Tick Tick);
