using CryBits.Gameplay.Server.Services;

namespace CryBits.Gameplay.Server.Chat;

/// <summary>Per-character saved store for chat channel cooldown timestamps.</summary>
public sealed class ChatCooldownStore() : CharacterSectionStore(SectionNameValue)
{
    /// <summary>The save section name for chat cooldowns.</summary>
    public const string SectionNameValue = "rpg.chat_cooldowns";
}
