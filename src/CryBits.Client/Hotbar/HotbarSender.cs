using CryBits.Client.Commands;
using CryBits.Gameplay.Shared.Hotbar;

namespace CryBits.Client.Hotbar;

/// <summary>Uses hotbar bindings and binds items to them.</summary>
/// <param name="connection">The session's outgoing connection.</param>
public sealed class HotbarSender(IClientCommandConnection connection)
{
    /// <summary>Triggers one hotbar binding.</summary>
    public Task<ClientCommandResult> UseHotbarAsync(int hotbarSlot, CancellationToken cancellationToken = default) =>
        connection.SendModuleCommandAsync(new UseHotbar(hotbarSlot), cancellationToken);

    /// <summary>Binds an inventory slot's item to a hotbar position; slot -1 clears it.</summary>
    public Task<ClientCommandResult> BindHotbarAsync(
        int hotbarSlot,
        int inventorySlot,
        CancellationToken cancellationToken = default
    ) => connection.SendModuleCommandAsync(new BindHotbar(hotbarSlot, inventorySlot), cancellationToken);
}
