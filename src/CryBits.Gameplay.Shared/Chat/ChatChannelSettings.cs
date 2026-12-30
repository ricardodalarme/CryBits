using CryBits.Content.Rules;

namespace CryBits.Gameplay.Shared.Chat;

/// <summary>Finds the settings of a chat channel.</summary>
public static class ChatChannelSettings
{
    extension(ChatRules rules)
    {
        /// <summary>The settings of a channel, or <see langword="null"/> for private and system lines.</summary>
        /// <param name="channel">The channel.</param>
        public ChatChannelRules? For(ChatChannel channel) =>
            channel switch
            {
                ChatChannel.Local => rules.Say,
                ChatChannel.Global => rules.Global,
                ChatChannel.Party => rules.Party,
                ChatChannel.Trade => rules.Trade,
                _ => null,
            };
    }
}
