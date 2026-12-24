using CryBits.Networking.Messages;

namespace CryBits.Networking.Commands;

/// <summary>
/// Stable wire ids and ranges of the generated gameplay command messages.
/// </summary>
/// <remarks>
/// The ids are sourced from the generated <see cref="MessageIds"/> table, so a
/// schema change that renumbers a command fails to compile here instead of
/// silently moving a wire identity. Ranges are append-only:
/// <c>11..29</c>, <c>46..47</c>, <c>50..51</c>, and <c>54</c> commands, <c>30..45</c>,
/// <c>48..49</c>, and <c>52..56</c> events, <c>9..10</c> keyframes. Id <c>22</c> is
/// retired and never reused.
/// </remarks>
public static class GameplayCommandIds
{
    /// <summary>Wire id of the first gameplay command.</summary>
    public const ushort First = MessageIds.Move;

    /// <summary>Wire id of the last gameplay command.</summary>
    public const ushort Last = MessageIds.EventAnswer;

    /// <summary>Wire id of a command.</summary>
    /// <param name="kind">Command kind.</param>
    /// <returns>The stable id declared by the schema.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not declared.</exception>
    public static ushort MessageId(GameplayCommandKind kind) => kind switch
    {
        GameplayCommandKind.Move => MessageIds.Move,
        GameplayCommandKind.Attack => MessageIds.Attack,
        GameplayCommandKind.UseItem => MessageIds.UseItem,
        GameplayCommandKind.UseHotbar => MessageIds.UseHotbar,
        GameplayCommandKind.Equip => MessageIds.Equip,
        GameplayCommandKind.Unequip => MessageIds.Unequip,
        GameplayCommandKind.DropItem => MessageIds.DropItem,
        GameplayCommandKind.PickupItem => MessageIds.PickupItem,
        GameplayCommandKind.ShopBuy => MessageIds.ShopBuy,
        GameplayCommandKind.ShopSell => MessageIds.ShopSell,
        GameplayCommandKind.Chat => MessageIds.Chat,
        GameplayCommandKind.PartyInvite => MessageIds.PartyInvite,
        GameplayCommandKind.PartyAccept => MessageIds.PartyAccept,
        GameplayCommandKind.PartyLeave => MessageIds.PartyLeave,
        GameplayCommandKind.TradeInvite => MessageIds.TradeInvite,
        GameplayCommandKind.TradeOffer => MessageIds.TradeOffer,
        GameplayCommandKind.TradeConfirm => MessageIds.TradeConfirm,
        GameplayCommandKind.TradeCancel => MessageIds.TradeCancel,
        GameplayCommandKind.AllocateStat => MessageIds.AllocateStat,
        GameplayCommandKind.Interact => MessageIds.Interact,
        GameplayCommandKind.MoveItem => MessageIds.MoveItem,
        GameplayCommandKind.BindHotbar => MessageIds.BindHotbar,
        GameplayCommandKind.DialogueChoose => MessageIds.DialogueChoose,
        GameplayCommandKind.CancelStatus => MessageIds.CancelStatus,
        GameplayCommandKind.CastSpell => MessageIds.CastSpell,
        GameplayCommandKind.BindSpell => MessageIds.BindSpell,
        GameplayCommandKind.EventInteract => MessageIds.EventInteract,
        GameplayCommandKind.EventAnswer => MessageIds.EventAnswer,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "The command kind is not declared by the gameplay schema."),
    };

    /// <summary>Returns whether an id is a gameplay command.</summary>
    /// <param name="messageId">Stable wire id.</param>
    /// <returns><see langword="true"/> when <paramref name="messageId"/> is a declared command.</returns>
    public static bool IsCommand(ushort messageId) => TryGetKind(messageId, out _);

    /// <summary>Maps a command id onto its kind.</summary>
    /// <param name="messageId">Stable wire id.</param>
    /// <param name="kind">Command kind when the id is a gameplay command.</param>
    /// <returns><see langword="true"/> when the id is a declared gameplay command.</returns>
    public static bool TryGetKind(ushort messageId, out GameplayCommandKind kind)
    {
        switch (messageId)
        {
            case MessageIds.Move:
                kind = GameplayCommandKind.Move;
                return true;
            case MessageIds.Attack:
                kind = GameplayCommandKind.Attack;
                return true;
            case MessageIds.UseItem:
                kind = GameplayCommandKind.UseItem;
                return true;
            case MessageIds.UseHotbar:
                kind = GameplayCommandKind.UseHotbar;
                return true;
            case MessageIds.Equip:
                kind = GameplayCommandKind.Equip;
                return true;
            case MessageIds.Unequip:
                kind = GameplayCommandKind.Unequip;
                return true;
            case MessageIds.DropItem:
                kind = GameplayCommandKind.DropItem;
                return true;
            case MessageIds.PickupItem:
                kind = GameplayCommandKind.PickupItem;
                return true;
            case MessageIds.ShopBuy:
                kind = GameplayCommandKind.ShopBuy;
                return true;
            case MessageIds.ShopSell:
                kind = GameplayCommandKind.ShopSell;
                return true;
            case MessageIds.Chat:
                kind = GameplayCommandKind.Chat;
                return true;
            case MessageIds.PartyInvite:
                kind = GameplayCommandKind.PartyInvite;
                return true;
            case MessageIds.PartyAccept:
                kind = GameplayCommandKind.PartyAccept;
                return true;
            case MessageIds.PartyLeave:
                kind = GameplayCommandKind.PartyLeave;
                return true;
            case MessageIds.TradeInvite:
                kind = GameplayCommandKind.TradeInvite;
                return true;
            case MessageIds.TradeOffer:
                kind = GameplayCommandKind.TradeOffer;
                return true;
            case MessageIds.TradeConfirm:
                kind = GameplayCommandKind.TradeConfirm;
                return true;
            case MessageIds.TradeCancel:
                kind = GameplayCommandKind.TradeCancel;
                return true;
            case MessageIds.AllocateStat:
                kind = GameplayCommandKind.AllocateStat;
                return true;
            case MessageIds.Interact:
                kind = GameplayCommandKind.Interact;
                return true;
            case MessageIds.MoveItem:
                kind = GameplayCommandKind.MoveItem;
                return true;
            case MessageIds.BindHotbar:
                kind = GameplayCommandKind.BindHotbar;
                return true;
            case MessageIds.DialogueChoose:
                kind = GameplayCommandKind.DialogueChoose;
                return true;
            case MessageIds.CancelStatus:
                kind = GameplayCommandKind.CancelStatus;
                return true;
            case MessageIds.CastSpell:
                kind = GameplayCommandKind.CastSpell;
                return true;
            case MessageIds.BindSpell:
                kind = GameplayCommandKind.BindSpell;
                return true;
            case MessageIds.EventInteract:
                kind = GameplayCommandKind.EventInteract;
                return true;
            case MessageIds.EventAnswer:
                kind = GameplayCommandKind.EventAnswer;
                return true;
            default:
                kind = default;
                return false;
        }
    }
}
