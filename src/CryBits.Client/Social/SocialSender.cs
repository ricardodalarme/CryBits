using CryBits.Client.Commands;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Social;

namespace CryBits.Client.Social;

/// <summary>Sends emotes, profile changes and inspections.</summary>
/// <param name="connection">The session's outgoing connection.</param>
public sealed class SocialSender(IClientCommandConnection connection)
{
    /// <summary>Makes one of the game's gestures.</summary>
    public Task<ClientCommandResult> UseEmoteAsync(
        ContentId<EmoteDefinition> emote,
        CancellationToken cancellationToken = default
    ) => connection.SendModuleCommandAsync(new UseEmote(emote), cancellationToken);

    /// <summary>Looks at what another player, or oneself, leaves open. Answered with a player-inspected event.</summary>
    public Task<ClientCommandResult> InspectAsync(EntityKey target, CancellationToken cancellationToken = default) =>
        connection.SendTargetAsync(target, static handle => new InspectPlayer(handle), cancellationToken);

    /// <summary>Changes what others may see about the player.</summary>
    public Task<ClientCommandResult> SetProfileAsync(
        string about,
        bool hideLevel,
        bool hideEquipment,
        CancellationToken cancellationToken = default
    ) => connection.SendModuleCommandAsync(new SetProfile(about, hideLevel, hideEquipment), cancellationToken);
}
