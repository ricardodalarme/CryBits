using CryBits.Client.Commands;
using CryBits.Content.Definitions.Spells;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Spells;

namespace CryBits.Client.Spells;

/// <summary>Casts known spells and binds them to the hotbar.</summary>
/// <param name="connection">The session's outgoing connection.</param>
public sealed class SpellSender(IClientCommandConnection connection)
{
    /// <summary>Casts a known spell.</summary>
    public Task<ClientCommandResult> CastSpellAsync(
        ContentId<SpellDefinition> spellId,
        EntityKey target,
        CancellationToken cancellationToken = default
    ) =>
        connection.SendModuleCommandAsync(
            new CastSpell(
                spellId,
                connection.WireIdOf(target) is { } wire ? new EntityHandle(wire, 1) : EntityHandle.None
            ),
            cancellationToken
        );

    /// <summary>Requests that a known spell be put on a hotbar position.</summary>
    public Task<ClientCommandResult> BindSpellAsync(
        int hotbarSlot,
        ContentId<SpellDefinition> spellId,
        CancellationToken cancellationToken = default
    ) => connection.SendModuleCommandAsync(new BindSpell(hotbarSlot, spellId), cancellationToken);
}
