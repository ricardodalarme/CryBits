using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Chat;

/// <summary>One chat line.</summary>
/// <param name="Channel">The channel.</param>
/// <param name="Message">The message.</param>
/// <param name="TargetName">The target name.</param>
[Command("rpg.chat")]
public readonly partial record struct SendChat(ChatChannel Channel, string Message, string TargetName);
