using CryBits.Contracts.Chat;
using CryBits.Contracts.Combat;
using CryBits.Contracts.Dialogues;
using CryBits.Contracts.Equipment;
using CryBits.Contracts.Events;
using CryBits.Contracts.GroundItems;
using CryBits.Contracts.Hotbar;
using CryBits.Contracts.Inventory;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Party;
using CryBits.Contracts.Progression;
using CryBits.Contracts.Shops;
using CryBits.Contracts.Statuses;
using CryBits.Contracts.Trade;
using CryBits.Contracts.Spells;
using CryBits.Client.Commands;
using CryBits.Client.Connection;
using CryBits.Client.Events;
using CryBits.Client.Modules;
using CryBits.Client.Startup;
using CryBits.Content.Definitions;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Rendering.Views;
using System.Buffers;
using System.Text;

namespace CryBits.Client.Session;

/// <summary>
/// The requests of the local player: movement, gameplay, chat, administration and module commands. The server
/// decides every one of them; the next snapshot or event shows the result.
/// </summary>
public sealed class ClientCommands : ICommandSink
{
    private readonly ClientLink _link;
    private readonly ClientSession _session;
    private readonly ClientRuntime _runtime;
    private readonly ClientUiLocalPlayer _localPlayer;
    private readonly ClientModuleHost _modules;
    private readonly MoveInputHistory _moves;
    private readonly FrameSequence _commandSequences = new(initialSequence: 1);

    internal ClientCommands(
        ClientLink link,
        ClientSession session,
        ClientRuntime runtime,
        ClientUiLocalPlayer localPlayer,
        ClientModuleHost modules,
        MoveInputHistory moves)
    {
        _link = link;
        _session = session;
        _runtime = runtime;
        _localPlayer = localPlayer;
        _modules = modules;
        _moves = moves;
    }

    /// <summary>The number of module commands that could not be encoded or sent.</summary>
    public long ModuleCommandFailures { get; private set; }

    /// <summary>Sends the movement input of one tick.</summary>
    /// <param name="heading">The direction to walk, or <see cref="Heading.None"/> to stand.</param>
    /// <param name="run">Whether to run.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public async Task<ClientCommandResult> SendMoveAsync(
        Heading heading,
        bool run,
        CancellationToken cancellationToken = default)
    {
        if (_localPlayer.Key.IsEmpty)
        {
            return ClientCommandResult.Fail("The session has no placed local player yet.");
        }

        if (!_session.CanSendCommands || _link.Connection is null)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        if (!_runtime.Synchronizer.World.TryGet(_localPlayer.Key, out ReplicaEntity? local))
        {
            return ClientCommandResult.Fail("The local player is not in the replica yet.");
        }

        MovementMode mode = run ? MovementMode.Run : MovementMode.Walk;
        uint sequence = _commandSequences.Next(MessageChannel.Commands);
        var actor = new EntityHandle(0, 0);
        var encoder = new ClientCommandEncoder(actor, local.WireId);
        var framed = new System.Buffers.ArrayBufferWriter<byte>(64);
        if (!encoder.TryEncode(
                new MoveCommand(actor, sequence, heading.Value, mode),
                framed,
                out CommandEncodeError error))
        {
            return ClientCommandResult.Fail("The move could not be encoded: " + error.Detail);
        }

        _runtime.Prediction?.Predict(PendingCommand.Move(sequence, heading, mode));
        byte[] bundle = _moves.Add(sequence, framed.WrittenSpan.ToArray());

        try
        {
            await _link.Connection.SendFramedAsync(ChannelKind.Movement, bundle, cancellationToken).ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _moves.Remove(sequence);
            _runtime.Prediction?.Reject(sequence);
            return ClientCommandResult.Fail("The move could not be sent: " + exception.Message);
        }
    }

    /// <summary>Sends a chat line to nearby players.</summary>
    public async Task<ClientCommandResult> SendChatAsync(
        string message,
        CancellationToken cancellationToken = default)
    {
        if (!_session.CanSendCommands || _link.Connection is null)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        if (string.IsNullOrWhiteSpace(message))
        {
            return ClientCommandResult.Fail("A message is required.");
        }

        // The wire and the simulation hold 256 bytes; sending more would cut the line without a word.
        if (Encoding.UTF8.GetByteCount(message) > FixedString256.Capacity)
        {
            return ClientCommandResult.Fail("That message is too long.");
        }

        return await SendCommandAsync(
            (actor, sequence) => new ChatCommand(
                actor,
                sequence,
                CryBits.Contracts.Chat.ChatChannel.Local,
                FixedString256.From(message),
                default),
            "chat message",
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends an administrative command to the server; its authorization check decides the result.</summary>
    public async Task<ClientCommandResult> SendAdminCommandAsync(
        AdminActionKind action,
        string target = "",
        string text = "",
        Guid map = default,
        int x = 0,
        int y = 0,
        CancellationToken cancellationToken = default)
    {
        if (!_session.CanSendCommands || _link.Connection is null)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        if (Encoding.UTF8.GetByteCount(target ?? string.Empty) > 128
            || Encoding.UTF8.GetByteCount(text ?? string.Empty) > 256)
        {
            return ClientCommandResult.Fail("The administrative command text is too long.");
        }

        try
        {
            await _link.SendAsync(
                    MessageIds.AdminCommandRequest,
                    new AdminCommandRequest(
                        action,
                        target ?? string.Empty,
                        text ?? string.Empty,
                        map,
                        x,
                        y),
                    cancellationToken)
                .ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    /// <summary>Asks the server to spend one unspent stat point on an attribute of the local player.</summary>
    /// <param name="attribute">The attribute that receives the point.</param>
    /// <param name="cancellationToken">A token that cancels the send.</param>
    /// <returns>
    /// Success when the request was sent. The server decides whether a point is spent; the next snapshot
    /// carries the result.
    /// </returns>
    public async Task<ClientCommandResult> AllocateStatAsync(
        AttributeKind attribute,
        CancellationToken cancellationToken = default)
    {
        if (!_session.CanSendCommands || _link.Connection is null)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        return await SendCommandAsync(
            (actor, sequence) => new AllocateStatCommand(actor, sequence, attribute),
            "stat allocation",
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Spends one stat point on a content-defined stat.</summary>
    /// <param name="statKey">The stable key of the stat, such as <c>luck</c>.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public async Task<ClientCommandResult> AllocateNamedStatAsync(
        string statKey,
        CancellationToken cancellationToken = default)
    {
        if (!_session.CanSendCommands || _link.Connection is null)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        return await SendCommandAsync(
            (actor, sequence) => new AllocateStatCommand(actor, sequence, statKey),
            "stat allocation",
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Requests cancellation of one of the local player's own positive active statuses.</summary>
    /// <param name="statusId">The status definition identity to cancel.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public async Task<ClientCommandResult> CancelStatusAsync(
        ContentId<StatusDefinition> statusId,
        CancellationToken cancellationToken = default)
    {
        if (!_session.CanSendCommands || _link.Connection is null)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        return await SendCommandAsync(
            (actor, sequence) => new CancelStatusCommand(actor, sequence, statusId),
            "status cancellation",
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Attacks another entity, or with an empty key swings the way the character faces.</summary>
    public Task<ClientCommandResult> AttackAsync(EntityKey target, CancellationToken cancellationToken = default) =>
        target.IsEmpty
            ? SendAsync((actor, sequence) => new AttackCommand(actor, sequence, EntityHandle.None), "attack", cancellationToken)
            : SendTargetAsync(target, (actor, sequence, handle) => new AttackCommand(actor, sequence, handle), "attack", cancellationToken);

    /// <summary>Casts a known spell.</summary>
    /// <param name="spellId">The spell.</param>
    /// <param name="target">The chosen character, or empty for none.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public Task<ClientCommandResult> CastSpellAsync(
        ContentId<SpellDefinition> spellId, EntityKey target, CancellationToken cancellationToken = default) =>
        SendModuleCommandAsync(
            new CastSpell(
                spellId,
                !target.IsEmpty && _runtime.Synchronizer.World.TryGet(target, out ReplicaEntity? aimed)
                    ? new EntityHandle(aimed.WireId.Value, 1)
                    : EntityHandle.None),
            cancellationToken);

    /// <summary>Requests that a known spell be put on a hotbar position.</summary>
    /// <param name="hotbarSlot">The hotbar position.</param>
    /// <param name="spellId">The spell.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public Task<ClientCommandResult> BindSpellAsync(
        int hotbarSlot,
        ContentId<SpellDefinition> spellId,
        CancellationToken cancellationToken = default) =>
        SendModuleCommandAsync(new BindSpell(hotbarSlot, spellId), cancellationToken);

    /// <summary>Picks up an item lying on the ground.</summary>
    public Task<ClientCommandResult> PickUpAsync(EntityKey groundItem, CancellationToken cancellationToken = default) =>
        SendTargetAsync(groundItem, (actor, sequence, handle) => new PickupItemCommand(actor, sequence, handle), "pickup", cancellationToken);

    /// <summary>Drops items from one inventory slot onto the ground.</summary>
    /// <param name="slot">The zero-based inventory slot.</param>
    /// <param name="amount">The positive number of items to drop.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent. The server answers with a drop event or a refusal.</returns>
    public Task<ClientCommandResult> DropItemAsync(int slot, int amount = 1, CancellationToken cancellationToken = default) =>
        SendAsync((actor, sequence) => new DropItemCommand(actor, sequence, slot, amount), "drop", cancellationToken);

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

    /// <summary>Takes off the item of one absolute equipment slot index, including content-defined slots.</summary>
    /// <param name="slotIndex">The zero-based absolute slot index.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public Task<ClientCommandResult> UnequipSlotAsync(int slotIndex, CancellationToken cancellationToken = default) =>
        SendAsync((actor, sequence) => new UnequipCommand(actor, sequence, slotIndex), "unequip", cancellationToken);

    /// <summary>Talks to another entity. A shop keeper answers with <see cref="ClientEventKind.ShopOpened"/>.</summary>
    public Task<ClientCommandResult> InteractAsync(EntityKey target, CancellationToken cancellationToken = default) =>
        SendTargetAsync(target, (actor, sequence, handle) => new InteractCommand(actor, sequence, handle), "interaction", cancellationToken);

    /// <summary>Invites another player into the local player's party.</summary>
    /// <param name="target">The player to invite.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent. The server answers with a party event or a refusal.</returns>
    public Task<ClientCommandResult> PartyInviteAsync(EntityKey target, CancellationToken cancellationToken = default) =>
        SendTargetAsync(
            target,
            (actor, sequence, handle) => new PartyInviteCommand(actor, sequence, handle),
            "party invite",
            cancellationToken);

    /// <summary>Accepts a party invitation from another player.</summary>
    /// <param name="leader">The player that sent the invitation.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent. The server answers with a party event or a refusal.</returns>
    public Task<ClientCommandResult> PartyAcceptAsync(EntityKey leader, CancellationToken cancellationToken = default) =>
        SendTargetAsync(
            leader,
            (actor, sequence, handle) => new PartyAcceptCommand(actor, sequence, handle),
            "party accept",
            cancellationToken);

    /// <summary>Leaves the local player's party.</summary>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent. The server answers with a party event or a refusal.</returns>
    public Task<ClientCommandResult> PartyLeaveAsync(CancellationToken cancellationToken = default) =>
        SendAsync((actor, sequence) => new PartyLeaveCommand(actor, sequence), "party leave", cancellationToken);

    /// <summary>Invites another player to trade.</summary>
    /// <param name="target">The player to trade with.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent. The server answers with a trade event or a refusal.</returns>
    public Task<ClientCommandResult> TradeInviteAsync(EntityKey target, CancellationToken cancellationToken = default) =>
        SendTargetAsync(
            target,
            (actor, sequence, handle) => new TradeInviteCommand(actor, sequence, handle),
            "trade invite",
            cancellationToken);

    /// <summary>Offers items from one inventory slot in the open trade.</summary>
    /// <param name="target">The other participant.</param>
    /// <param name="inventorySlot">The zero-based inventory slot to offer from.</param>
    /// <param name="amount">The number of items to offer; must be positive.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent. The server answers with a trade event or a refusal.</returns>
    public Task<ClientCommandResult> TradeOfferAsync(
        EntityKey target,
        int inventorySlot,
        int amount,
        CancellationToken cancellationToken = default) =>
        SendTargetAsync(
            target,
            (actor, sequence, handle) => new TradeOfferCommand(actor, sequence, handle, inventorySlot, amount),
            "trade offer",
            cancellationToken);

    /// <summary>Confirms the local player's side of the trade.</summary>
    /// <param name="target">The other participant.</param>
    /// <param name="offerVersion">
    /// The offer version from the last trade update the client applied, or
    /// <see cref="TradeConfirmCommand.CurrentOfferVersion"/> to confirm the current version.
    /// </param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent. The server answers with a trade event or a refusal.</returns>
    public Task<ClientCommandResult> TradeConfirmAsync(
        EntityKey target,
        int offerVersion = TradeConfirmCommand.CurrentOfferVersion,
        CancellationToken cancellationToken = default) =>
        SendTargetAsync(
            target,
            (actor, sequence, handle) => new TradeConfirmCommand(actor, sequence, handle, offerVersion),
            "trade confirm",
            cancellationToken);

    /// <summary>Cancels the local player's trade.</summary>
    /// <param name="target">The other participant.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent. The server answers with a trade event or a refusal.</returns>
    public Task<ClientCommandResult> TradeCancelAsync(EntityKey target, CancellationToken cancellationToken = default) =>
        SendTargetAsync(
            target,
            (actor, sequence, handle) => new TradeCancelCommand(actor, sequence, handle),
            "trade cancel",
            cancellationToken);

    /// <summary>Answers the open conversation node, or leaves it with <see cref="DialogueChooseCommand.Leave"/>.</summary>
    public Task<ClientCommandResult> ChooseDialogueAsync(
        int node,
        int choice,
        CancellationToken cancellationToken = default) =>
        SendAsync(
            (actor, sequence) => new DialogueChooseCommand(actor, sequence, node, choice),
            "dialogue choice",
            cancellationToken);

    /// <summary>Uses the map event with this index.</summary>
    public Task<ClientCommandResult> UseEventAsync(int placement, CancellationToken cancellationToken = default) =>
        SendAsync(
            (actor, sequence) => new EventInteractCommand(actor, sequence, placement),
            "event use",
            cancellationToken);

    /// <summary>Reads on from, or answers, what a map event shows.</summary>
    public Task<ClientCommandResult> AnswerEventAsync(int step, int choice, CancellationToken cancellationToken = default) =>
        SendAsync(
            (actor, sequence) => new EventAnswerCommand(actor, sequence, step, choice),
            "event answer",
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

    /// <summary>Sends one module command of the local player.</summary>
    /// <typeparam name="T">The module command type.</typeparam>
    /// <param name="command">The command value; entity handles name session aliases.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the command was framed and sent.</returns>
    public async Task<ClientCommandResult> SendModuleCommandAsync<T>(
        T command,
        CancellationToken cancellationToken = default)
        where T : struct
    {
        try
        {
            if (!_session.CanSendCommands || _link.Connection is null)
            {
                return ClientCommandResult.Fail("The session is not live.");
            }

            if (_localPlayer.Key.IsEmpty
                || !_runtime.Synchronizer.World.TryGet(_localPlayer.Key, out ReplicaEntity? local))
            {
                return ClientCommandResult.Fail("The session has no placed local player yet.");
            }

            if (!_modules.Commands.TryEncode(typeof(T), command, out ushort contract, out byte[] payload))
            {
                return ClientCommandResult.Fail("The module command could not be encoded.");
            }

            uint sequence = _commandSequences.Next(MessageChannel.Commands);
            var message = new ModuleCommand(local.WireId.Value, sequence, contract, payload);
            var body = new ArrayBufferWriter<byte>(64);
            if (!MessageRegistry.TryWrite(MessageIds.ModuleCommand, message, body))
            {
                return ClientCommandResult.Fail("The module command could not be written.");
            }

            if (body.WrittenCount > FrameCodec.GetMaxPayloadLength(MessageChannel.Commands))
            {
                return ClientCommandResult.Fail("The module command is too large to send.");
            }

            var framed = new ArrayBufferWriter<byte>(FrameCodec.StreamHeaderLength + body.WrittenCount);
            FrameCodec.Write(
                framed,
                FrameCodec.CreateHeader(
                    MessageIds.ModuleCommand,
                    FrameFlags.None,
                    MessageChannel.Commands,
                    sequence,
                    body.WrittenSpan),
                body.WrittenSpan);

            await _link.Connection.SendFramedAsync(ChannelKind.Commands, framed.WrittenMemory, cancellationToken)
                .ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
        {
            return ClientCommandResult.Fail("The module command could not be sent: " + exception.Message);
        }
    }

    /// <inheritdoc />
    void ICommandSink.Send<T>(in T command) => _ = SendModuleCommandObservedAsync(command);

    private async Task SendModuleCommandObservedAsync<T>(T command)
        where T : struct
    {
        ClientCommandResult result;
        try
        {
            result = await SendModuleCommandAsync(command).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            result = ClientCommandResult.Fail(exception.Message);
        }

        if (!result.Succeeded)
        {
            ModuleCommandFailures++;
            System.Diagnostics.Debug.WriteLine(
                "A module command failed: " + (result.Error ?? "unknown error"));
        }
    }

    private Task<ClientCommandResult> SendAsync(
        Func<EntityHandle, uint, object> create,
        string name,
        CancellationToken cancellationToken,
        Func<uint, PendingCommand>? predicted = null) =>
        !_session.CanSendCommands || _link.Connection is null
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
        return !_session.CanSendCommands || _link.Connection is null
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

    /// <summary>Frames one command of the local player and sends it on the command channel.</summary>
    private async Task<ClientCommandResult> SendCommandAsync(
        Func<EntityHandle, uint, object> create,
        string name,
        CancellationToken cancellationToken,
        WireEntityLookup? targets = null,
        Func<uint, PendingCommand>? predicted = null)
    {
        if (_localPlayer.Key.IsEmpty)
        {
            return ClientCommandResult.Fail("The session has no placed local player yet.");
        }

        if (!_runtime.Synchronizer.World.TryGet(_localPlayer.Key, out ReplicaEntity? local))
        {
            return ClientCommandResult.Fail("The local player is not in the replica yet.");
        }

        // One sequence authority for every command: the payload sequence and the frame sequence come from
        // the same allocator, so the server can never see two different numbers for one request.
        uint sequence = _commandSequences.Next(MessageChannel.Commands);
        var actor = new EntityHandle(0, 0);
        var encoder = new ClientCommandEncoder(actor, local.WireId, targets);

        var payload = new ArrayBufferWriter<byte>(64);
        if (!encoder.TryEncode(create(actor, sequence), payload, out CommandEncodeError error))
        {
            return ClientCommandResult.Fail($"The {name} could not be encoded: " + error.Detail);
        }

        // Apply the predicted effect before awaiting the transport, so the character moves in the frame
        // the key was read. A failed send retires the pending command again.
        PendingCommand? pending = predicted?.Invoke(sequence);
        if (pending is { } pendingCommand)
        {
            _runtime.Prediction?.Predict(pendingCommand);
        }

        try
        {
            await _link.Connection!.SendFramedAsync(ChannelKind.Commands, payload.WrittenMemory, cancellationToken)
                .ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            if (pending is { } failedCommand)
            {
                _runtime.Prediction?.Reject(failedCommand.Sequence);
            }

            return ClientCommandResult.Fail($"The {name} could not be sent: " + exception.Message);
        }
    }

    /// <summary>Sends one already-framed gameplay command.</summary>
    /// <param name="framedPayload">The complete W5-C frame produced by the command encoder.</param>
    /// <param name="ct">Cancels the send.</param>
    /// <returns>A task that completes when the frame is queued.</returns>
    /// <exception cref="InvalidOperationException">The session is not live.</exception>
    public ValueTask SendCommandFrameAsync(ReadOnlyMemory<byte> framedPayload, CancellationToken ct)
    {
        if (!_session.CanSendCommands || _link.Connection is null)
        {
            throw new InvalidOperationException("The session is not active; commands cannot be sent.");
        }

        return _link.Connection.SendFramedAsync(ChannelKind.Commands, framedPayload, ct);
    }
}
