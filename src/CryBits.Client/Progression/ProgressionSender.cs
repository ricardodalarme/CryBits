using CryBits.Client.Commands;
using CryBits.Content.Definitions.Stats;
using CryBits.Gameplay.Shared.Progression;

namespace CryBits.Client.Progression;

/// <summary>Sends stat allocation requests.</summary>
/// <param name="connection">The session's outgoing connection.</param>
public sealed class ProgressionSender(IClientCommandConnection connection)
{
    /// <summary>Asks the server to spend one unspent stat point on an attribute of the local player.</summary>
    /// <param name="attribute">The attribute that receives the point.</param>
    /// <param name="cancellationToken">A token that cancels the send.</param>
    /// <returns>
    /// Success when the request was sent. The server decides whether a point is spent; the next snapshot
    /// carries the result.
    /// </returns>
    public Task<ClientCommandResult> AllocateStatAsync(
        AttributeKind attribute,
        CancellationToken cancellationToken = default
    ) => connection.SendModuleCommandAsync(new AllocateStat(attribute, ""), cancellationToken);

    /// <summary>Spends one stat point on a content-defined stat.</summary>
    /// <param name="statKey">The stable key of the stat, such as <c>luck</c>.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public Task<ClientCommandResult> AllocateNamedStatAsync(
        string statKey,
        CancellationToken cancellationToken = default
    ) => connection.SendModuleCommandAsync(new AllocateStat(default, statKey), cancellationToken);
}
