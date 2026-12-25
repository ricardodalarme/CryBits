using System.Buffers;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Reflection;
using CryBits.Contracts.Modules;
using CryBits.Contracts.Modules.Wire;
using CryBits.Networking.Errors;

namespace CryBits.Networking.Messages;

/// <summary>Turns the engine's messages into bytes and back, by wire number.</summary>
public static class MessageRegistry
{
    private static readonly FrozenDictionary<ushort, Entry> Entries = new[]
    {
        Define<ClientHello>(MessageIds.ClientHello, MessageChannel.Control),
        Define<ServerHello>(MessageIds.ServerHello, MessageChannel.Control),
        Define<Authenticate>(MessageIds.Authenticate, MessageChannel.Control),
        Define<AuthResult>(MessageIds.AuthResult, MessageChannel.Control),
        Define<SelectCharacter>(MessageIds.SelectCharacter, MessageChannel.Control),
        Define<ContentManifest>(MessageIds.ContentManifest, MessageChannel.Control),
        Define<ZoneReady>(MessageIds.ZoneReady, MessageChannel.Control),
        Define<ProtocolError>(MessageIds.ProtocolError, MessageChannel.Control),
        Define<KeyframeRequest>(MessageIds.KeyframeRequest, MessageChannel.Control),
        Define<KeyframeResponse>(MessageIds.KeyframeResponse, MessageChannel.Bulk),
        Define<Move>(MessageIds.Move, MessageChannel.Commands),
        Define<Attack>(MessageIds.Attack, MessageChannel.Commands),
        Define<UseItem>(MessageIds.UseItem, MessageChannel.Commands),
        Define<UseHotbar>(MessageIds.UseHotbar, MessageChannel.Commands),
        Define<Equip>(MessageIds.Equip, MessageChannel.Commands),
        Define<Unequip>(MessageIds.Unequip, MessageChannel.Commands),
        Define<DropItem>(MessageIds.DropItem, MessageChannel.Commands),
        Define<PickupItem>(MessageIds.PickupItem, MessageChannel.Commands),
        Define<ShopBuy>(MessageIds.ShopBuy, MessageChannel.Commands),
        Define<ShopSell>(MessageIds.ShopSell, MessageChannel.Commands),
        Define<Chat>(MessageIds.Chat, MessageChannel.Commands),
        Define<PartyInvite>(MessageIds.PartyInvite, MessageChannel.Commands),
        Define<PartyAccept>(MessageIds.PartyAccept, MessageChannel.Commands),
        Define<PartyLeave>(MessageIds.PartyLeave, MessageChannel.Commands),
        Define<TradeInvite>(MessageIds.TradeInvite, MessageChannel.Commands),
        Define<TradeOffer>(MessageIds.TradeOffer, MessageChannel.Commands),
        Define<TradeConfirm>(MessageIds.TradeConfirm, MessageChannel.Commands),
        Define<TradeCancel>(MessageIds.TradeCancel, MessageChannel.Commands),
        Define<ChatMessage>(MessageIds.ChatMessage, MessageChannel.Control),
        Define<DamageDealt>(MessageIds.DamageDealt, MessageChannel.Control),
        Define<EntityDied>(MessageIds.EntityDied, MessageChannel.Control),
        Define<EntityRespawned>(MessageIds.EntityRespawned, MessageChannel.Control),
        Define<ExperienceAwarded>(MessageIds.ExperienceAwarded, MessageChannel.Control),
        Define<LevelUp>(MessageIds.LevelUp, MessageChannel.Control),
        Define<CommandRejected>(MessageIds.CommandRejected, MessageChannel.Control),
        Define<ItemUsed>(MessageIds.ItemUsed, MessageChannel.Control),
        Define<ItemEquipped>(MessageIds.ItemEquipped, MessageChannel.Control),
        Define<ItemUnequipped>(MessageIds.ItemUnequipped, MessageChannel.Control),
        Define<ItemDropped>(MessageIds.ItemDropped, MessageChannel.Control),
        Define<ItemPickedUp>(MessageIds.ItemPickedUp, MessageChannel.Control),
        Define<ShopPurchase>(MessageIds.ShopPurchase, MessageChannel.Control),
        Define<ShopSale>(MessageIds.ShopSale, MessageChannel.Control),
        Define<PartyChanged>(MessageIds.PartyChanged, MessageChannel.Control),
        Define<TradeCommitted>(MessageIds.TradeCommitted, MessageChannel.Control),
        Define<AllocateStat>(MessageIds.AllocateStat, MessageChannel.Commands),
        Define<Interact>(MessageIds.Interact, MessageChannel.Commands),
        Define<ShopOpened>(MessageIds.ShopOpened, MessageChannel.Control),
        Define<ShopClosed>(MessageIds.ShopClosed, MessageChannel.Control),
        Define<MoveItem>(MessageIds.MoveItem, MessageChannel.Commands),
        Define<BindHotbar>(MessageIds.BindHotbar, MessageChannel.Commands),
        Define<DialogueShown>(MessageIds.DialogueShown, MessageChannel.Control),
        Define<DialogueClosed>(MessageIds.DialogueClosed, MessageChannel.Control),
        Define<DialogueChoose>(MessageIds.DialogueChoose, MessageChannel.Commands),
        Define<EventInteract>(MessageIds.EventInteract, MessageChannel.Commands),
        Define<EventAnswer>(MessageIds.EventAnswer, MessageChannel.Commands),
        Define<PartyRoster>(MessageIds.PartyRoster, MessageChannel.Control),
        Define<TradeUpdated>(MessageIds.TradeUpdated, MessageChannel.Control),
        Define<CancelStatus>(MessageIds.CancelStatus, MessageChannel.Commands),
        Define<CastSpell>(MessageIds.CastSpell, MessageChannel.Commands),
        Define<BindSpell>(MessageIds.BindSpell, MessageChannel.Commands),
        Define<SpellNotice>(MessageIds.SpellNotice, MessageChannel.Control),
        Define<EventCue>(MessageIds.EventCue, MessageChannel.Control),
        Define<VisualCue>(MessageIds.VisualCue, MessageChannel.Control),
        Define<MapMarks>(MessageIds.MapMarks, MessageChannel.Control),
        Define<MapExplored>(MessageIds.MapExplored, MessageChannel.Control),
        Define<Register>(MessageIds.Register, MessageChannel.Control),
        Define<RegisterResult>(MessageIds.RegisterResult, MessageChannel.Control),
        Define<CreateCharacter>(MessageIds.CreateCharacter, MessageChannel.Control),
        Define<DeleteCharacter>(MessageIds.DeleteCharacter, MessageChannel.Control),
        Define<CharacterList>(MessageIds.CharacterList, MessageChannel.Control),
        Define<SnapshotAck>(MessageIds.SnapshotAck, MessageChannel.Control),
        Define<ModuleCommand>(MessageIds.ModuleCommand, MessageChannel.Commands),
        Define<ModuleEvent>(MessageIds.ModuleEvent, MessageChannel.Control),
        Define<RequestPasswordReset>(MessageIds.RequestPasswordReset, MessageChannel.Control),
        Define<PasswordResetRequested>(MessageIds.PasswordResetRequested, MessageChannel.Control),
        Define<ResetPassword>(MessageIds.ResetPassword, MessageChannel.Control),
        Define<ChangePassword>(MessageIds.ChangePassword, MessageChannel.Control),
        Define<DeleteAccount>(MessageIds.DeleteAccount, MessageChannel.Control),
        Define<DeleteAccountWithToken>(MessageIds.DeleteAccountWithToken, MessageChannel.Control),
        Define<AccountActionResult>(MessageIds.AccountActionResult, MessageChannel.Control),
        Define<AdminCommandRequest>(MessageIds.AdminCommandRequest, MessageChannel.Control),
        Define<AdminCommandResult>(MessageIds.AdminCommandResult, MessageChannel.Control),
        Define<LoginHello>(MessageIds.LoginHello, MessageChannel.Control),
        Define<LoginResult>(MessageIds.LoginResult, MessageChannel.Control),
        Define<AccountActionAuthenticate>(MessageIds.AccountActionAuthenticate, MessageChannel.Control),
        Define<AccountActionAuthenticated>(MessageIds.AccountActionAuthenticated, MessageChannel.Control),
    }.ToFrozenDictionary(entry => entry.Id);

    private delegate bool Writer(object message, IBufferWriter<byte> output);

    private delegate bool Reader(ReadOnlySpan<byte> payload, out object? message);

    /// <summary>Every message, in number order.</summary>
    public static ImmutableArray<(ushort Id, string Name, Type Type)> Messages { get; } =
        [.. Entries.Values.OrderBy(e => e.Id).Select(e => (e.Id, e.Name, e.Type))];

    /// <summary>The channel a message belongs on.</summary>
    public static bool TryGetChannel(ushort messageId, out MessageChannel channel)
    {
        var known = Entries.TryGetValue(messageId, out var entry);
        channel = known ? entry!.Channel : default;
        return known;
    }

    /// <summary>Appends the bytes of a message.</summary>
    /// <returns>False when the number is unknown or <paramref name="message"/> is another type.</returns>
    /// <exception cref="ProtocolEncodeException">A value is over its limit.</exception>
    public static bool TryWrite(ushort messageId, object message, IBufferWriter<byte> writer)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(writer);
        return Entries.TryGetValue(messageId, out var entry) && entry.Write(message, writer);
    }

    /// <summary>Reads a message from bytes that may come from anyone.</summary>
    public static bool TryRead(ushort messageId, ReadOnlySpan<byte> payload, out object? message) =>
        TryRead(messageId, payload, out message, out _);

    /// <summary>Reads a message and says why it could not be read.</summary>
    public static bool TryRead(
        ushort messageId,
        ReadOnlySpan<byte> payload,
        out object? message,
        out ProtocolDecodeError error)
    {
        message = null;
        error = default;
        if (!Entries.TryGetValue(messageId, out var entry))
        {
            error = new ProtocolDecodeError(ProtocolDecodeErrorCode.UnknownMessageId, $"Unknown message {messageId}.");
            return false;
        }

        if (!entry.Read(payload, out message))
        {
            error = new ProtocolDecodeError(
                ProtocolDecodeErrorCode.MalformedPayload,
                $"Message {entry.Name} is truncated, has trailing bytes or holds an invalid value.");
            return false;
        }

        return true;
    }

    private static Entry Define<T>(ushort id, MessageChannel channel)
        where T : struct, IWireContract<T> => new(
        id,
        typeof(T).GetCustomAttribute<MessageAttribute>()!.Name,
        typeof(T),
        channel,
        static (message, output) =>
        {
            if (message is not T value)
            {
                return false;
            }

            if (value is IBoundedMessage bounded && bounded.Violation() is { } violation)
            {
                throw new ProtocolEncodeException(violation);
            }

            try
            {
                var writer = new WireWriter(output);
                T.Write(ref writer, in value);
            }
            catch (InvalidOperationException exception)
            {
                throw new ProtocolEncodeException(exception.Message, exception);
            }

            return true;
        },
        (ReadOnlySpan<byte> payload, out object? message) =>
        {
            if (!MessageWireBounds.Validate(id, payload))
            {
                message = null;
                return false;
            }

            var ok = WireContract.TryRead<T>(payload, out var value)
                && (value is not IBoundedMessage bounded || bounded.Violation() is null);
            message = ok ? value : null;
            return ok;
        });

    private sealed record Entry(ushort Id, string Name, Type Type, MessageChannel Channel, Writer Write, Reader Read);
}
