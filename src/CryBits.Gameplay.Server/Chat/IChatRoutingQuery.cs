using CryBits.Gameplay.Shared.Chat;
using CryBits.Contracts.Common;
using CryBits.Core.Collections;
using CryBits.Core.Ids;

namespace CryBits.Gameplay.Server.Chat;

/// <summary>
/// The party and trade audience seam of the chat system.
/// </summary>
/// <remarks>
/// <para>
/// Party membership and trade sessions are owned by W4-J's world-coordinator registries. Until that
/// package lands, the chat system can validate only the sender's local state. When a routing query is
/// injected, the chat system asks whether the sender may address a <see cref="ChatChannel.Party"/> or
/// <see cref="ChatChannel.Trade"/> audience; a negative answer is rejected as
/// <see cref="CommandRejectionReason.Unauthorized"/>.
/// </para>
/// <para>
/// A <see langword="null"/> query is the documented seam: party and trade messages are accepted and the
/// emitted <see cref="CryBits.Gameplay.Shared.Chat.ChatMessageEvent"/> is the routing fact the
/// server delivers once W4-J exists. The chat system never invents a party or trade aggregate.
/// </para>
/// <para>
/// An implementation is a tick-local cache over the current party and trade registries: it must answer
/// from memory, must not perform I/O, database access, or network calls, and must not mutate the world.
/// The chat system calls it on the tick thread for every party or trade message.
/// </para>
/// </remarks>
public interface IChatRoutingQuery
{
    /// <summary>Determines whether a sender may address a channel's audience.</summary>
    /// <param name="sender">The durable identity of the sender.</param>
    /// <param name="channel">
    /// The addressed channel; implementations are asked only for
    /// <see cref="ChatChannel.Party"/> and <see cref="ChatChannel.Trade"/>.
    /// </param>
    /// <returns><see langword="true"/> when the sender belongs to the addressed audience.</returns>
    bool CanRoute(EntityKey sender, ChatChannel channel);

    /// <summary>Fills in everyone who hears a line of a group channel, the sender included.</summary>
    /// <param name="sender">The durable identity of the sender.</param>
    /// <param name="channel">A group channel, such as <see cref="ChatChannel.Party"/>.</param>
    /// <param name="members">Room for the members.</param>
    /// <returns>How many were filled in; zero when the group is not known.</returns>
    int Audience(EntityKey sender, ChatChannel channel, Span<EntityKey> members) => 0;

    /// <summary>Finds a player of the whole server by name, however it is capitalised.</summary>
    /// <param name="name">What was typed.</param>
    /// <param name="player">The player.</param>
    /// <param name="exactName">The name as the player has it.</param>
    bool TryFindPlayer(string name, out EntityKey player, out FixedString64 exactName)
    {
        player = EntityKey.Empty;
        exactName = default;
        return false;
    }
}
