using System.Buffers;
using System.Globalization;
using System.Text;
using CryBits.Client.Commands;
using CryBits.Client.Connection;
using CryBits.Client.Events;
using CryBits.Content.Definitions;
using CryBits.Contracts.Movement;
using CryBits.Contracts.Movement.Free;
using CryBits.Core.Collections;
using CryBits.Core.Ids;
using CryBits.Gameplay.Shared.Chat;
using CryBits.Gameplay.Shared.Combat;
using CryBits.Gameplay.Shared.Cutscenes;
using CryBits.Gameplay.Shared.Dialogues;
using CryBits.Gameplay.Shared.Equipment;
using CryBits.Gameplay.Shared.Events;
using CryBits.Gameplay.Shared.GroundItems;
using CryBits.Gameplay.Shared.Hotbar;
using CryBits.Gameplay.Shared.Inventory;
using CryBits.Gameplay.Shared.Party;
using CryBits.Gameplay.Shared.Progression;
using CryBits.Gameplay.Shared.Shops;
using CryBits.Gameplay.Shared.Social;
using CryBits.Gameplay.Shared.Spells;
using CryBits.Gameplay.Shared.Statuses;
using CryBits.Gameplay.Shared.Trade;
using CryBits.Networking.Abstractions;
using CryBits.Networking.Framing;
using CryBits.Networking.Messages;
using CryBits.Rendering.Views;

namespace CryBits.Client.Session;

/// <summary>
/// The requests of the local player: movement, gameplay, chat, administration and module commands. The server
/// decides every one of them; the next snapshot or event shows the result.
/// </summary>
public sealed class ClientCommands
{
    private readonly ClientLink _link;
    private readonly ClientSession _session;
    private readonly ClientRuntime _runtime;
    private readonly ClientUiLocalPlayer _localPlayer;
    private readonly ISessionModules _modules;
    private readonly MoveInputHistory _moves;
    private readonly FrameSequence _commandSequences = new(initialSequence: 1);

    internal ClientCommands(
        ClientLink link,
        ClientSession session,
        ClientRuntime runtime,
        ClientUiLocalPlayer localPlayer,
        ISessionModules modules,
        MoveInputHistory moves
    )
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
        CancellationToken cancellationToken = default
    )
    {
        if (_localPlayer.Key.IsEmpty)
        {
            return ClientCommandResult.Fail("The session has no placed local player yet.");
        }

        if (!_session.CanSendCommands || _link.Connection is null)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        if (!_runtime.Synchronizer.World.TryGet(_localPlayer.Key, out var local))
        {
            return ClientCommandResult.Fail("The local player is not in the replica yet.");
        }

        var mode = run ? MovementMode.Run : MovementMode.Walk;
        var sequence = _commandSequences.Next(MessageChannel.Commands);
        var body = new ArrayBufferWriter<byte>(16);
        var framed = new ArrayBufferWriter<byte>(64);
        if (
            !MessageRegistry.TryWrite(
                MessageIds.Move,
                new Move(local.WireId.Value, sequence, heading.Value, mode),
                body
            )
        )
        {
            return ClientCommandResult.Fail("The move could not be encoded.");
        }

        FrameCodec.Write(
            framed,
            FrameCodec.CreateHeader(
                MessageIds.Move,
                FrameFlags.None,
                MessageChannel.Commands,
                sequence,
                body.WrittenSpan
            ),
            body.WrittenSpan
        );

        _runtime.Prediction?.Predict(PendingCommand.Move(sequence, heading, mode));
        var bundle = _moves.Add(sequence, framed.WrittenSpan.ToArray());

        try
        {
            await _link
                .Connection.SendFramedAsync(ChannelKind.Movement, bundle, cancellationToken)
                .ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _moves.Remove(sequence);
            _runtime.Prediction?.Reject(sequence);
            return ClientCommandResult.Fail("The move could not be sent: " + exception.Message);
        }
    }

    /// <summary>Sends a chat line to nearby players, or one that starts with a command.</summary>
    public Task<ClientCommandResult> SendChatAsync(string message, CancellationToken cancellationToken = default) =>
        SendLineAsync(ChatChannel.Local, string.Empty, message, cancellationToken);

    /// <summary>Sends a private line to one player.</summary>
    public Task<ClientCommandResult> SendWhisperAsync(
        string to,
        string message,
        CancellationToken cancellationToken = default
    ) => SendLineAsync(ChatChannel.Private, to, message, cancellationToken);

    private async Task<ClientCommandResult> SendLineAsync(
        ChatChannel channel,
        string to,
        string message,
        CancellationToken cancellationToken
    )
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

        return await SendModuleCommandAsync(new SendChat(channel, message, to), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Sends an administrative command to the server; its authorization check decides the result.</summary>
    public async Task<ClientCommandResult> SendAdminCommandAsync(
        AdminActionKind action,
        string target = "",
        string text = "",
        Guid map = default,
        int x = 0,
        int y = 0,
        CancellationToken cancellationToken = default
    )
    {
        if (!_session.CanSendCommands || _link.Connection is null)
        {
            return ClientCommandResult.Fail("The session is not live.");
        }

        if (
            Encoding.UTF8.GetByteCount(target ?? string.Empty) > 128
            || Encoding.UTF8.GetByteCount(text ?? string.Empty) > 256
        )
        {
            return ClientCommandResult.Fail("The administrative command text is too long.");
        }

        try
        {
            await _link
                .SendAsync(
                    MessageIds.AdminCommandRequest,
                    new AdminCommandRequest(action, target ?? string.Empty, text ?? string.Empty, map, x, y),
                    cancellationToken
                )
                .ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (ClientProtocolException exception)
        {
            return ClientCommandResult.Fail(exception.Message);
        }
    }

    /// <summary>Sends a ban or mute command with an optional duration token and reason.</summary>
    /// <param name="action">The moderation action: <see cref="AdminActionKind.Ban"/>, <see cref="AdminActionKind.Unban"/>, <see cref="AdminActionKind.Mute"/> or <see cref="AdminActionKind.Unmute"/>.</param>
    /// <param name="target">The player, account, character or address.</param>
    /// <param name="reason">The reason shown to the target and in the record, or blank.</param>
    /// <param name="duration">A duration such as <c>30m</c>, <c>12h</c> or <c>3d</c>, or blank for the role default.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public async Task<ClientCommandResult> SendModerationCommandAsync(
        AdminActionKind action,
        string target,
        string reason = "",
        string duration = "",
        CancellationToken cancellationToken = default
    )
    {
        if (
            action
            is not (AdminActionKind.Ban or AdminActionKind.Unban or AdminActionKind.Mute or AdminActionKind.Unmute)
        )
        {
            return ClientCommandResult.Fail("The action is not a moderation command.");
        }

        var minutes = 0;
        if (!string.IsNullOrWhiteSpace(duration) && !TryParseDurationMinutes(duration, out minutes))
        {
            return ClientCommandResult.Fail("The duration must look like 30m, 12h or 3d.");
        }

        return await SendAdminCommandAsync(
                action,
                target,
                reason ?? string.Empty,
                Guid.Empty,
                minutes,
                0,
                cancellationToken
            )
            .ConfigureAwait(false);
    }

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
    ) => SendModuleCommandAsync(new AllocateStat(attribute, ""), cancellationToken);

    /// <summary>Spends one stat point on a content-defined stat.</summary>
    /// <param name="statKey">The stable key of the stat, such as <c>luck</c>.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public Task<ClientCommandResult> AllocateNamedStatAsync(
        string statKey,
        CancellationToken cancellationToken = default
    ) => SendModuleCommandAsync(new AllocateStat(default, statKey), cancellationToken);

    /// <summary>Requests cancellation of one of the local player's own positive active statuses.</summary>
    /// <param name="statusId">The status definition identity to cancel.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public Task<ClientCommandResult> CancelStatusAsync(
        ContentId<StatusDefinition> statusId,
        CancellationToken cancellationToken = default
    ) => SendModuleCommandAsync(new CancelStatus(statusId), cancellationToken);

    /// <summary>Attacks another entity, or with an empty key swings the way the character faces.</summary>
    public Task<ClientCommandResult> AttackAsync(EntityKey target, CancellationToken cancellationToken = default) =>
        target.IsEmpty
            ? SendModuleCommandAsync(new Attack(EntityHandle.None), cancellationToken)
            : SendTargetAsync(target, static handle => new Attack(handle), cancellationToken);

    /// <summary>Casts a known spell.</summary>
    /// <param name="spellId">The spell.</param>
    /// <param name="target">The chosen character, or empty for none.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public Task<ClientCommandResult> CastSpellAsync(
        ContentId<SpellDefinition> spellId,
        EntityKey target,
        CancellationToken cancellationToken = default
    ) =>
        SendModuleCommandAsync(
            new CastSpell(
                spellId,
                !target.IsEmpty && _runtime.Synchronizer.World.TryGet(target, out var aimed)
                    ? new EntityHandle(aimed.WireId.Value, 1)
                    : EntityHandle.None
            ),
            cancellationToken
        );

    /// <summary>Requests that a known spell be put on a hotbar position.</summary>
    /// <param name="hotbarSlot">The hotbar position.</param>
    /// <param name="spellId">The spell.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public Task<ClientCommandResult> BindSpellAsync(
        int hotbarSlot,
        ContentId<SpellDefinition> spellId,
        CancellationToken cancellationToken = default
    ) => SendModuleCommandAsync(new BindSpell(hotbarSlot, spellId), cancellationToken);

    /// <summary>Picks up an item lying on the ground.</summary>
    public Task<ClientCommandResult> PickUpAsync(EntityKey groundItem, CancellationToken cancellationToken = default) =>
        SendTargetAsync(groundItem, static handle => new PickUpItem(handle), cancellationToken);

    /// <summary>Drops items from one inventory slot onto the ground.</summary>
    /// <param name="slot">The zero-based inventory slot.</param>
    /// <param name="amount">The positive number of items to drop.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent. The server answers with a drop event or a refusal.</returns>
    public Task<ClientCommandResult> DropItemAsync(
        int slot,
        int amount = 1,
        CancellationToken cancellationToken = default
    ) => SendModuleCommandAsync(new DropItem(slot, amount), cancellationToken);

    /// <summary>Uses the item of one inventory slot.</summary>
    public Task<ClientCommandResult> UseItemAsync(int slot, CancellationToken cancellationToken = default) =>
        SendModuleCommandAsync(new UseItem(slot), cancellationToken);

    /// <summary>Triggers one hotbar binding.</summary>
    public Task<ClientCommandResult> UseHotbarAsync(int hotbarSlot, CancellationToken cancellationToken = default) =>
        SendModuleCommandAsync(new UseHotbar(hotbarSlot), cancellationToken);

    /// <summary>Equips the item of one inventory slot.</summary>
    public Task<ClientCommandResult> EquipAsync(int slot, CancellationToken cancellationToken = default) =>
        SendModuleCommandAsync(new EquipItem(slot), cancellationToken);

    /// <summary>Takes off the item of one equipment slot.</summary>
    public Task<ClientCommandResult> UnequipAsync(EquipmentSlot slot, CancellationToken cancellationToken = default) =>
        SendModuleCommandAsync(new UnequipItem(slot, UnequipItem.NoSlotIndex), cancellationToken);

    /// <summary>Takes off the item of one absolute equipment slot index, including content-defined slots.</summary>
    /// <param name="slotIndex">The zero-based absolute slot index.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent.</returns>
    public Task<ClientCommandResult> UnequipSlotAsync(int slotIndex, CancellationToken cancellationToken = default) =>
        SendModuleCommandAsync(new UnequipItem(EquipmentSlot.Weapon, slotIndex), cancellationToken);

    /// <summary>Talks to another entity. A shop keeper answers with <see cref="ShopOpenedRaised"/>.</summary>
    public Task<ClientCommandResult> InteractAsync(EntityKey target, CancellationToken cancellationToken = default) =>
        SendTargetAsync(target, static handle => new Interact(handle), cancellationToken);

    /// <summary>Invites another player into the local player's party.</summary>
    /// <param name="target">The player to invite.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent. The server answers with a party event or a refusal.</returns>
    public Task<ClientCommandResult> PartyInviteAsync(
        EntityKey target,
        CancellationToken cancellationToken = default
    ) => SendTargetAsync(target, static handle => new InviteToParty(handle), cancellationToken);

    /// <summary>Accepts a party invitation from another player.</summary>
    /// <param name="leader">The player that sent the invitation.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent. The server answers with a party event or a refusal.</returns>
    public Task<ClientCommandResult> PartyAcceptAsync(
        EntityKey leader,
        CancellationToken cancellationToken = default
    ) => SendTargetAsync(leader, static handle => new AcceptParty(handle), cancellationToken);

    /// <summary>Leaves the local player's party.</summary>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent. The server answers with a party event or a refusal.</returns>
    public Task<ClientCommandResult> PartyLeaveAsync(CancellationToken cancellationToken = default) =>
        SendModuleCommandAsync(new LeaveParty(), cancellationToken);

    /// <summary>Invites another player to trade.</summary>
    /// <param name="target">The player to trade with.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent. The server answers with a trade event or a refusal.</returns>
    public Task<ClientCommandResult> TradeInviteAsync(
        EntityKey target,
        CancellationToken cancellationToken = default
    ) => SendTargetAsync(target, static handle => new InviteToTrade(handle), cancellationToken);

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
        CancellationToken cancellationToken = default
    ) => SendTargetAsync(target, handle => new OfferTrade(handle, inventorySlot, amount), cancellationToken);

    /// <summary>Confirms the local player's side of the trade.</summary>
    /// <param name="target">The other participant.</param>
    /// <param name="offerVersion">
    /// The offer version from the last trade update the client applied, or
    /// <see cref="ConfirmTrade.CurrentOfferVersion"/> to confirm the current version.
    /// </param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent. The server answers with a trade event or a refusal.</returns>
    public Task<ClientCommandResult> TradeConfirmAsync(
        EntityKey target,
        int offerVersion = ConfirmTrade.CurrentOfferVersion,
        CancellationToken cancellationToken = default
    ) => SendTargetAsync(target, handle => new ConfirmTrade(handle, offerVersion), cancellationToken);

    /// <summary>Cancels the local player's trade.</summary>
    /// <param name="target">The other participant.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the request was sent. The server answers with a trade event or a refusal.</returns>
    public Task<ClientCommandResult> TradeCancelAsync(
        EntityKey target,
        CancellationToken cancellationToken = default
    ) => SendTargetAsync(target, static handle => new CancelTrade(handle), cancellationToken);

    /// <summary>Answers the open conversation node, or leaves it with <see cref="ChooseDialogue.Leave"/>.</summary>
    public Task<ClientCommandResult> ChooseDialogueAsync(
        int node,
        int choice,
        CancellationToken cancellationToken = default
    ) => SendModuleCommandAsync(new ChooseDialogue(node, choice), cancellationToken);

    /// <summary>Uses the map event with this index.</summary>
    public Task<ClientCommandResult> UseEventAsync(int placement, CancellationToken cancellationToken = default) =>
        SendModuleCommandAsync(new UseEvent(placement), cancellationToken);

    /// <summary>Reads on from, or answers, what a map event shows.</summary>
    public Task<ClientCommandResult> AnswerEventAsync(
        int step,
        int choice,
        CancellationToken cancellationToken = default
    ) => SendModuleCommandAsync(new AnswerEvent(step, choice), cancellationToken);

    /// <summary>Makes one of the game's gestures.</summary>
    public Task<ClientCommandResult> UseEmoteAsync(
        ContentId<EmoteDefinition> emote,
        CancellationToken cancellationToken = default
    ) => SendModuleCommandAsync(new UseEmote(emote), cancellationToken);

    /// <summary>Looks at what another player, or oneself, leaves open. Answered with <see cref="PlayerInspectedRaised"/>.</summary>
    public Task<ClientCommandResult> InspectAsync(EntityKey target, CancellationToken cancellationToken = default) =>
        SendTargetAsync(target, static handle => new InspectPlayer(handle), cancellationToken);

    /// <summary>Changes what others may see about the player.</summary>
    public Task<ClientCommandResult> SetProfileAsync(
        string about,
        bool hideLevel,
        bool hideEquipment,
        CancellationToken cancellationToken = default
    ) => SendModuleCommandAsync(new SetProfile(about, hideLevel, hideEquipment), cancellationToken);

    /// <summary>Stops watching the cutscene.</summary>
    public Task<ClientCommandResult> SkipCutsceneAsync(CancellationToken cancellationToken = default) =>
        SendModuleCommandAsync(new SkipCutscene(), cancellationToken);

    /// <summary>Moves, merges, swaps, or splits inventory stacks.</summary>
    public Task<ClientCommandResult> MoveItemAsync(
        int from,
        int to,
        int amount,
        CancellationToken cancellationToken = default
    ) => SendModuleCommandAsync(new MoveItem(from, to, amount), cancellationToken);

    /// <summary>Binds an inventory slot's item to a hotbar position; slot -1 clears it.</summary>
    public Task<ClientCommandResult> BindHotbarAsync(
        int hotbarSlot,
        int inventorySlot,
        CancellationToken cancellationToken = default
    ) => SendModuleCommandAsync(new BindHotbar(hotbarSlot, inventorySlot), cancellationToken);

    /// <summary>Buys from a shop.</summary>
    public Task<ClientCommandResult> BuyAsync(
        ContentId<ShopDefinition> shop,
        ContentId<ItemDefinition> item,
        int amount,
        CancellationToken cancellationToken = default
    ) => SendModuleCommandAsync(new BuyItem(shop, item, amount), cancellationToken);

    /// <summary>Sells to a shop.</summary>
    public Task<ClientCommandResult> SellAsync(
        ContentId<ShopDefinition> shop,
        ContentId<ItemDefinition> item,
        int amount,
        CancellationToken cancellationToken = default
    ) => SendModuleCommandAsync(new SellItem(shop, item, amount), cancellationToken);

    /// <summary>Sends one module command of the local player.</summary>
    /// <typeparam name="T">The module command type.</typeparam>
    /// <param name="command">The command value; entity handles name session aliases.</param>
    /// <param name="cancellationToken">Cancels the send.</param>
    /// <returns>Success when the command was framed and sent.</returns>
    public async Task<ClientCommandResult> SendModuleCommandAsync<T>(
        T command,
        CancellationToken cancellationToken = default
    )
        where T : struct
    {
        try
        {
            if (!_session.CanSendCommands || _link.Connection is null)
            {
                return ClientCommandResult.Fail("The session is not live.");
            }

            if (_localPlayer.Key.IsEmpty || !_runtime.Synchronizer.World.TryGet(_localPlayer.Key, out var local))
            {
                return ClientCommandResult.Fail("The session has no placed local player yet.");
            }

            if (!_modules.TryEncodeCommand(typeof(T), command, out var contract, out var payload))
            {
                return ClientCommandResult.Fail("The module command could not be encoded.");
            }

            var sequence = _commandSequences.Next(MessageChannel.Commands);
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
                    body.WrittenSpan
                ),
                body.WrittenSpan
            );

            await _link
                .Connection.SendFramedAsync(ChannelKind.Commands, framed.WrittenMemory, cancellationToken)
                .ConfigureAwait(false);
            return ClientCommandResult.Ok();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
        {
            return ClientCommandResult.Fail("The module command could not be sent: " + exception.Message);
        }
    }

    /// <summary>Sends one module command and counts a failure instead of throwing.</summary>
    /// <typeparam name="T">The module command type.</typeparam>
    /// <param name="command">The command value.</param>
    public void SendModuleCommand<T>(T command)
        where T : struct => _ = SendModuleCommandObservedAsync(command);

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
            System.Diagnostics.Debug.WriteLine("A module command failed: " + (result.Error ?? "unknown error"));
        }
    }

    /// <summary>Sends an already framed command over the commands channel.</summary>
    public ValueTask SendCommandFrameAsync(ReadOnlyMemory<byte> framedPayload, CancellationToken ct)
    {
        if (!_session.CanSendCommands || _link.Connection is null)
        {
            throw new InvalidOperationException("The session is not active; commands cannot be sent.");
        }

        return _link.Connection.SendFramedAsync(ChannelKind.Commands, framedPayload, ct);
    }

    private Task<ClientCommandResult> SendTargetAsync<T>(
        EntityKey target,
        Func<EntityHandle, T> create,
        CancellationToken cancellationToken
    )
        where T : struct =>
        _runtime.Synchronizer.World.TryGet(target, out var entity)
            ? SendModuleCommandAsync(create(Alias(entity)), cancellationToken)
            : Task.FromResult(ClientCommandResult.Fail("That is no longer there."));

    // Commands name other entities by the session's alias; the server turns it back into the entity.
    private static EntityHandle Alias(ReplicaEntity entity) => new(entity.WireId.Value, 1);

    private static bool TryParseDurationMinutes(string text, out int minutes)
    {
        minutes = 0;
        var token = text.Trim().ToLowerInvariant();
        if (
            token.Length < 2
            || !long.TryParse(
                token.AsSpan(0, token.Length - 1),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var amount
            )
            || amount <= 0
            || amount > 1_000_000
        )
        {
            return false;
        }

        var scale = token[^1] switch
        {
            'm' => 1L,
            'h' => 60L,
            'd' => 1440L,
            _ => 0L,
        };
        if (scale == 0 || amount > int.MaxValue / scale)
        {
            return false;
        }

        minutes = (int)(amount * scale);
        return true;
    }
}
