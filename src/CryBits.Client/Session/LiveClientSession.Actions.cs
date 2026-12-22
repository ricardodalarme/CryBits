using CryBits.Client.Commands;
using CryBits.Client.Events;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Rendering.Views;
using CryBits.Contracts;
using CryBits.Contracts.Commands;
using CryBits.Contracts.Components;
using CryBits.Contracts.Movement.Free;

namespace CryBits.Client.Session;

/// <summary>
/// The gameplay requests of the local player that protocol v1 already carries. The server decides every
/// one of them; the next snapshot or event shows the result.
/// </summary>
public sealed partial class LiveClientSession
{
    /// <summary>Sends the movement input of one tick.</summary>
    /// <param name="heading">The direction to walk, or <see cref="Heading.None"/> to stand.</param>
    /// <param name="run">Whether to run.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public Task<ClientCommandResult> SendMoveAsync(
        Heading heading,
        bool run,
        CancellationToken cancellationToken = default)
    {
        MovementMode mode = run ? MovementMode.Run : MovementMode.Walk;
        return SendAsync(
            (actor, sequence) => new MoveCommand(actor, sequence, heading.Value, mode),
            "move",
            cancellationToken,
            predicted: sequence => PendingCommand.Move(sequence, heading, mode));
    }

    /// <summary>Attacks another entity.</summary>
    public Task<ClientCommandResult> AttackAsync(EntityKey target, CancellationToken cancellationToken = default) =>
        SendTargetAsync(target, (actor, sequence, handle) => new AttackCommand(actor, sequence, handle), "attack", cancellationToken);

    /// <summary>Picks up an item lying on the ground.</summary>
    public Task<ClientCommandResult> PickUpAsync(EntityKey groundItem, CancellationToken cancellationToken = default) =>
        SendTargetAsync(groundItem, (actor, sequence, handle) => new PickupItemCommand(actor, sequence, handle), "pickup", cancellationToken);

    /// <summary>Uses the item of one inventory slot.</summary>
    public Task<ClientCommandResult> UseItemAsync(int slot, CancellationToken cancellationToken = default) =>
        SendAsync((actor, sequence) => new UseItemCommand(actor, sequence, slot), "item use", cancellationToken);

    /// <summary>Triggers one hotbar binding.</summary>
    public Task<ClientCommandResult> UseHotbarAsync(int hotbarSlot, CancellationToken cancellationToken = default) =>
        SendAsync((actor, sequence) => new UseHotbarCommand(actor, sequence, hotbarSlot), "hotbar use", cancellationToken);

    /// <summary>Equips the item of one inventory slot.</summary>
    public Task<ClientCommandResult> EquipAsync(int slot, CancellationToken cancellationToken = default) =>
        SendAsync((actor, sequence) => new EquipCommand(actor, sequence, slot), "equip", cancellationToken);

    /// <summary>Takes off the item of one equipment slot.</summary>
    public Task<ClientCommandResult> UnequipAsync(EquipmentSlot slot, CancellationToken cancellationToken = default) =>
        SendAsync((actor, sequence) => new UnequipCommand(actor, sequence, slot), "unequip", cancellationToken);

    /// <summary>Talks to another entity. A shop keeper answers with <see cref="ClientEventKind.ShopOpened"/>.</summary>
    public Task<ClientCommandResult> InteractAsync(EntityKey target, CancellationToken cancellationToken = default) =>
        SendTargetAsync(target, (actor, sequence, handle) => new InteractCommand(actor, sequence, handle), "interaction", cancellationToken);

    /// <summary>Answers the open conversation node, or leaves it with <see cref="DialogueChooseCommand.Leave"/>.</summary>
    public Task<ClientCommandResult> ChooseDialogueAsync(
        int node,
        int choice,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            (actor, sequence) => new DialogueChooseCommand(actor, sequence, node, choice),
            "dialogue choice",
            cancellationToken);

    /// <summary>Moves, merges, swaps, or splits inventory stacks.</summary>
    public Task<ClientCommandResult> MoveItemAsync(int from, int to, int amount, CancellationToken cancellationToken = default) =>
        SendAsync((actor, sequence) => new MoveItemCommand(actor, sequence, from, to, amount), "item move", cancellationToken);

    /// <summary>Binds an inventory slot's item to a hotbar position; slot -1 clears it.</summary>
    public Task<ClientCommandResult> BindHotbarAsync(int hotbarSlot, int inventorySlot, CancellationToken cancellationToken = default) =>
        SendAsync((actor, sequence) => new BindHotbarCommand(actor, sequence, hotbarSlot, inventorySlot), "hotbar binding", cancellationToken);

    /// <summary>Buys from a shop.</summary>
    public Task<ClientCommandResult> BuyAsync(
        ContentId<ShopDefinition> shop,
        ContentId<ItemDefinition> item,
        int amount,
        CancellationToken cancellationToken = default) =>
        SendAsync((actor, sequence) => new ShopBuyCommand(actor, sequence, shop, item, amount), "purchase", cancellationToken);

    /// <summary>Sells to a shop.</summary>
    public Task<ClientCommandResult> SellAsync(
        ContentId<ShopDefinition> shop,
        ContentId<ItemDefinition> item,
        int amount,
        CancellationToken cancellationToken = default) =>
        SendAsync((actor, sequence) => new ShopSellCommand(actor, sequence, shop, item, amount), "sale", cancellationToken);

    private Task<ClientCommandResult> SendAsync(
        Func<EntityHandle, uint, object> create,
        string name,
        CancellationToken cancellationToken,
        Func<uint, PendingCommand>? predicted = null) =>
        !_session.CanSendCommands || _connection is null
            ? Task.FromResult(ClientCommandResult.Fail("The session is not live."))
            : SendCommandAsync(create, name, cancellationToken, predicted: predicted);

    private Task<ClientCommandResult> SendTargetAsync(
        EntityKey target,
        Func<EntityHandle, uint, EntityHandle, object> create,
        string name,
        CancellationToken cancellationToken)
    {
        if (!_runtime.Synchronizer.World.TryGet(target, out ReplicaEntity? entity))
        {
            return Task.FromResult(ClientCommandResult.Fail("That is no longer there."));
        }

        // The command types name targets by local handle; the encoder turns it back into the wire alias.
        var handle = new EntityHandle(1, 1);
        WireEntityId alias = entity.WireId;
        return !_session.CanSendCommands || _connection is null
            ? Task.FromResult(ClientCommandResult.Fail("The session is not live."))
            : SendCommandAsync(
                (actor, sequence) => create(actor, sequence, handle),
                name,
                cancellationToken,
                (EntityHandle wanted, out WireEntityId id) =>
                {
                    id = alias;
                    return wanted == handle;
                });
    }
}
