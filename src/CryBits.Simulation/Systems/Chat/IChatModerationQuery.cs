using CryBits.Core.Ids;

namespace CryBits.Simulation.Systems.Chat;

/// <summary>
/// The mute and ban seam of the chat system.
/// </summary>
/// <remarks>
/// <para>
/// Mute and ban state is durable session data owned by the server and persistence layers, not by an
/// authoritative simulation component (there is no chat-status component in W3-A). The chat system asks
/// this port whether a sender may speak; the composition root supplies the implementation.
/// </para>
/// <para>
/// A <see langword="null"/> query means no moderation data is attached: every sender is allowed. That is
/// the valid configuration for a test or a host without persistence, and it never silently treats a
/// silenced player as allowed once a real implementation is injected.
/// </para>
/// <para>
/// An implementation is a tick-local cache: it must answer from memory, must not perform I/O, database
/// access, or network calls, and must not mutate the world. The chat system calls it on the tick thread
/// before any message is accepted, so blocking or allocating in it stalls the simulation.
/// </para>
/// </remarks>
public interface IChatModerationQuery
{
    /// <summary>Determines whether a sender is currently muted or banned from chat.</summary>
    /// <param name="sender">The durable identity of the sender.</param>
    /// <returns><see langword="true"/> when the sender must not send a message.</returns>
    bool IsSilenced(EntityKey sender);
}
