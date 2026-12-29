using CryBits.Client.Commands;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Combat;

namespace CryBits.Client.Combat;

/// <summary>Sends the local player's attacks.</summary>
/// <param name="connection">The session's outgoing connection.</param>
public sealed class CombatSender(IClientCommandConnection connection)
{
    /// <summary>Attacks another entity, or with an empty key swings the way the character faces.</summary>
    public Task<ClientCommandResult> AttackAsync(EntityKey target, CancellationToken cancellationToken = default) =>
        target.IsEmpty
            ? connection.SendModuleCommandAsync(new Attack(EntityHandle.None), cancellationToken)
            : connection.SendTargetAsync(target, static handle => new Attack(handle), cancellationToken);
}
