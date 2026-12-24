namespace CryBits.Networking.Commands;

/// <summary>
/// The gameplay facts the server sends outside the snapshot stream.
/// </summary>
/// <remarks>
/// Every kind maps to one generated message listed in <see cref="GameplayEventIds"/>.
/// Snapshot state is not an event: spawns, despawns, movement, warps, and vitals
/// are carried by the W5-D snapshot codec.
/// </remarks>
public enum GameplayEventKind : byte
{
    /// <summary>An accepted chat line (<c>ChatMessageEvent</c>).</summary>
    ChatMessage = 0,

    /// <summary>Damage applied to a victim (<c>DamageDealtEvent</c>).</summary>
    DamageDealt = 1,

    /// <summary>An entity died (<c>EntityDiedEvent</c>).</summary>
    EntityDied = 2,

    /// <summary>An entity respawned (<c>EntityRespawnedEvent</c>).</summary>
    EntityRespawned = 3,

    /// <summary>Experience was awarded (<c>ExperienceAwardedEvent</c>).</summary>
    ExperienceAwarded = 4,

    /// <summary>An entity reached a new level (<c>LevelUpEvent</c>).</summary>
    LevelUp = 5,

    /// <summary>A command was rejected (<c>CommandRejectedEvent</c>).</summary>
    CommandRejected = 6,

    /// <summary>An item was used (<c>ItemUsedEvent</c>).</summary>
    ItemUsed = 7,

    /// <summary>An item was equipped (<c>ItemEquippedEvent</c>).</summary>
    ItemEquipped = 8,

    /// <summary>An item was unequipped (<c>ItemUnequippedEvent</c>).</summary>
    ItemUnequipped = 9,

    /// <summary>An item was dropped (<c>ItemDroppedEvent</c>).</summary>
    ItemDropped = 10,

    /// <summary>An item was picked up (<c>ItemPickedUpEvent</c>).</summary>
    ItemPickedUp = 11,

    /// <summary>A shop purchase committed (<c>ShopPurchaseEvent</c>).</summary>
    ShopPurchase = 12,

    /// <summary>A shop sale committed (<c>ShopSaleEvent</c>).</summary>
    ShopSale = 13,

    /// <summary>Party membership changed (<c>PartyChangedEvent</c>).</summary>
    PartyChanged = 14,

    /// <summary>A trade committed (<c>TradeCommittedEvent</c>).</summary>
    TradeCommitted = 15,

    /// <summary>A shop opened (<c>ShopOpenedEvent</c>).</summary>
    ShopOpened = 16,

    /// <summary>A shop closed (<c>ShopClosedEvent</c>).</summary>
    ShopClosed = 17,

    /// <summary>A dialogue node was shown (<c>DialogueShownEvent</c>).</summary>
    DialogueShown = 18,

    /// <summary>A dialogue closed (<c>DialogueClosedEvent</c>).</summary>
    DialogueClosed = 19,

    /// <summary>A party roster was pushed (<c>PartyRosterEvent</c>).</summary>
    PartyRoster = 20,

    /// <summary>A trade session state changed (<c>TradeUpdatedEvent</c>).</summary>
    TradeUpdated = 21,

    /// <summary>A spell was started, cast, interrupted or learned.</summary>
    SpellNotice = 22,

    /// <summary>Something a map event shows or plays.</summary>
    EventCue = 23,

    /// <summary>A visual effect to show.</summary>
    VisualCue = 24,
}
