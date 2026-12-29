using CryBits.Client.Commands;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Social;

namespace CryBits.Client.Social;

/// <summary>Sends emotes.</summary>
/// <param name="connection">The session's outgoing connection.</param>
public sealed class SocialSender(IClientCommandConnection connection)
{
    /// <summary>Makes one of the game's gestures.</summary>
    public Task<ClientCommandResult> UseEmoteAsync(
        ContentId<EmoteDefinition> emote,
        CancellationToken cancellationToken = default
    ) => connection.SendModuleCommandAsync(new UseEmote(emote), cancellationToken);
}
