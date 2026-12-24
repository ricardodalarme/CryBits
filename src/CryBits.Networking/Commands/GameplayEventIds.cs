using CryBits.Networking.Messages;

namespace CryBits.Networking.Commands;

/// <summary>
/// Stable wire ids and ranges of the generated gameplay event and keyframe messages.
/// </summary>
/// <remarks>
/// Ranges are append-only: <c>9..10</c> snapshot keyframes, <c>30..45</c>,
/// <c>48..49</c>, and <c>52..56</c> gameplay events. The ids come from the generated
/// <see cref="MessageIds"/> table so renumbering a schema declaration is a compile error here.
/// </remarks>
public static class GameplayEventIds
{
    /// <summary>Wire id of the first gameplay event.</summary>
    public const ushort First = MessageIds.ChatMessage;

    /// <summary>Wire id of the last gameplay event.</summary>
    public const ushort Last = MessageIds.VisualCue;

    /// <summary>Wire id of the keyframe request the client sends.</summary>
    public const ushort KeyframeRequest = MessageIds.KeyframeRequest;

    /// <summary>Wire id of the keyframe response the server sends.</summary>
    public const ushort KeyframeResponse = MessageIds.KeyframeResponse;

    /// <summary>Wire id of an event.</summary>
    /// <param name="kind">Event kind.</param>
    /// <returns>The stable id declared by the schema.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not declared.</exception>
    public static ushort MessageId(GameplayEventKind kind) => kind switch
    {
        GameplayEventKind.ChatMessage => MessageIds.ChatMessage,
        GameplayEventKind.DamageDealt => MessageIds.DamageDealt,
        GameplayEventKind.EntityDied => MessageIds.EntityDied,
        GameplayEventKind.EntityRespawned => MessageIds.EntityRespawned,
        GameplayEventKind.ExperienceAwarded => MessageIds.ExperienceAwarded,
        GameplayEventKind.LevelUp => MessageIds.LevelUp,
        GameplayEventKind.CommandRejected => MessageIds.CommandRejected,
        GameplayEventKind.ItemUsed => MessageIds.ItemUsed,
        GameplayEventKind.ItemEquipped => MessageIds.ItemEquipped,
        GameplayEventKind.ItemUnequipped => MessageIds.ItemUnequipped,
        GameplayEventKind.ItemDropped => MessageIds.ItemDropped,
        GameplayEventKind.ItemPickedUp => MessageIds.ItemPickedUp,
        GameplayEventKind.ShopPurchase => MessageIds.ShopPurchase,
        GameplayEventKind.ShopSale => MessageIds.ShopSale,
        GameplayEventKind.PartyChanged => MessageIds.PartyChanged,
        GameplayEventKind.TradeCommitted => MessageIds.TradeCommitted,
        GameplayEventKind.ShopOpened => MessageIds.ShopOpened,
        GameplayEventKind.ShopClosed => MessageIds.ShopClosed,
        GameplayEventKind.DialogueShown => MessageIds.DialogueShown,
        GameplayEventKind.DialogueClosed => MessageIds.DialogueClosed,
        GameplayEventKind.PartyRoster => MessageIds.PartyRoster,
        GameplayEventKind.TradeUpdated => MessageIds.TradeUpdated,
        GameplayEventKind.SpellNotice => MessageIds.SpellNotice,
        GameplayEventKind.EventCue => MessageIds.EventCue,
        GameplayEventKind.VisualCue => MessageIds.VisualCue,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "The event kind is not declared by the gameplay schema."),
    };

    /// <summary>Returns whether an id is a gameplay event.</summary>
    /// <param name="messageId">Stable wire id.</param>
    /// <returns><see langword="true"/> when <paramref name="messageId"/> is a declared event.</returns>
    public static bool IsEvent(ushort messageId) => TryGetKind(messageId, out _);

    /// <summary>Maps an event id onto its kind.</summary>
    /// <param name="messageId">Stable wire id.</param>
    /// <param name="kind">Event kind when the id is a gameplay event.</param>
    /// <returns><see langword="true"/> when the id is a declared gameplay event.</returns>
    public static bool TryGetKind(ushort messageId, out GameplayEventKind kind)
    {
        switch (messageId)
        {
            case MessageIds.ChatMessage:
                kind = GameplayEventKind.ChatMessage;
                return true;
            case MessageIds.DamageDealt:
                kind = GameplayEventKind.DamageDealt;
                return true;
            case MessageIds.EntityDied:
                kind = GameplayEventKind.EntityDied;
                return true;
            case MessageIds.EntityRespawned:
                kind = GameplayEventKind.EntityRespawned;
                return true;
            case MessageIds.ExperienceAwarded:
                kind = GameplayEventKind.ExperienceAwarded;
                return true;
            case MessageIds.LevelUp:
                kind = GameplayEventKind.LevelUp;
                return true;
            case MessageIds.CommandRejected:
                kind = GameplayEventKind.CommandRejected;
                return true;
            case MessageIds.ItemUsed:
                kind = GameplayEventKind.ItemUsed;
                return true;
            case MessageIds.ItemEquipped:
                kind = GameplayEventKind.ItemEquipped;
                return true;
            case MessageIds.ItemUnequipped:
                kind = GameplayEventKind.ItemUnequipped;
                return true;
            case MessageIds.ItemDropped:
                kind = GameplayEventKind.ItemDropped;
                return true;
            case MessageIds.ItemPickedUp:
                kind = GameplayEventKind.ItemPickedUp;
                return true;
            case MessageIds.ShopPurchase:
                kind = GameplayEventKind.ShopPurchase;
                return true;
            case MessageIds.ShopSale:
                kind = GameplayEventKind.ShopSale;
                return true;
            case MessageIds.PartyChanged:
                kind = GameplayEventKind.PartyChanged;
                return true;
            case MessageIds.TradeCommitted:
                kind = GameplayEventKind.TradeCommitted;
                return true;
            case MessageIds.ShopOpened:
                kind = GameplayEventKind.ShopOpened;
                return true;
            case MessageIds.ShopClosed:
                kind = GameplayEventKind.ShopClosed;
                return true;
            case MessageIds.DialogueShown:
                kind = GameplayEventKind.DialogueShown;
                return true;
            case MessageIds.DialogueClosed:
                kind = GameplayEventKind.DialogueClosed;
                return true;
            case MessageIds.PartyRoster:
                kind = GameplayEventKind.PartyRoster;
                return true;
            case MessageIds.TradeUpdated:
                kind = GameplayEventKind.TradeUpdated;
                return true;
            case MessageIds.EventCue:
                kind = GameplayEventKind.EventCue;
                return true;
            case MessageIds.VisualCue:
                kind = GameplayEventKind.VisualCue;
                return true;
            case MessageIds.SpellNotice:
                kind = GameplayEventKind.SpellNotice;
                return true;
            default:
                kind = default;
                return false;
        }
    }
}
