using System.Collections.Immutable;
using CryBits.Content.Definitions;

namespace CryBits.Content.Catalogs;

/// <summary>Resolves a game's configured chat channels from a <see cref="ContentSnapshot"/>.</summary>
public static class ChatChannelCatalog
{
    extension(ChatChannelDefinition)
    {
        /// <summary>The channels of a game, in the order of its content.</summary>
        /// <param name="content">The loaded content.</param>
        public static ImmutableArray<ChatChannelDefinition> Of(ContentSnapshot content)
        {
            ArgumentNullException.ThrowIfNull(content);
            var defined = content.Definitions.Get<ChatChannelDefinition>().All;
            return defined.IsEmpty ? ChatChannelDefinition.BuiltIn : [.. defined];
        }

        /// <summary>The channel a line without a command goes to: the first nearby one that can be written.</summary>
        /// <param name="content">The loaded content.</param>
        public static ChatChannelDefinition? Default(ContentSnapshot content)
        {
            var channels = ChatChannelDefinition.Of(content);
            return channels.FirstOrDefault(static c => c is { Range: ChatRange.Near, ReadOnly: false })
                ?? channels.FirstOrDefault(static c => !c.ReadOnly);
        }
    }
}
