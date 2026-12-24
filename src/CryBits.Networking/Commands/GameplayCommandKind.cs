namespace CryBits.Networking.Commands;

/// <summary>
/// The gameplay commands a client can send, one per W3-B command contract.
/// </summary>
/// <remarks>
/// The enum names the gameplay command messages in the order they were
/// introduced. The numeric value is not wire data; the generated message id
/// is. Use <see cref="GameplayCommandIds.MessageId(GameplayCommandKind)"/> for
/// the id.
/// </remarks>
public enum GameplayCommandKind : byte
{
    /// <summary>One cardinal step (<c>MoveCommand</c>).</summary>
    Move = 0,

    /// <summary>Attack one target (<c>AttackCommand</c>).</summary>
    Attack = 1,

    /// <summary>Use one inventory slot (<c>UseItemCommand</c>).</summary>
    UseItem = 2,

    /// <summary>Trigger one hotbar binding (<c>UseHotbarCommand</c>).</summary>
    UseHotbar = 3,

    /// <summary>Equip an inventory slot (<c>EquipCommand</c>).</summary>
    Equip = 4,

    /// <summary>Unequip an equipment slot (<c>UnequipCommand</c>).</summary>
    Unequip = 5,

    /// <summary>Drop an inventory amount (<c>DropItemCommand</c>).</summary>
    DropItem = 6,

    /// <summary>Pick up a ground item (<c>PickupItemCommand</c>).</summary>
    PickupItem = 7,

    /// <summary>Buy from a shop (<c>ShopBuyCommand</c>).</summary>
    ShopBuy = 8,

    /// <summary>Sell to a shop (<c>ShopSellCommand</c>).</summary>
    ShopSell = 9,

    /// <summary>Send chat (<c>ChatCommand</c>).</summary>
    Chat = 10,

    /// <summary>Invite a party member (<c>PartyInviteCommand</c>).</summary>
    PartyInvite = 12,

    /// <summary>Accept a party invitation (<c>PartyAcceptCommand</c>).</summary>
    PartyAccept = 13,

    /// <summary>Leave a party (<c>PartyLeaveCommand</c>).</summary>
    PartyLeave = 14,

    /// <summary>Invite a trade partner (<c>TradeInviteCommand</c>).</summary>
    TradeInvite = 15,

    /// <summary>Offer an inventory amount to a trade (<c>TradeOfferCommand</c>).</summary>
    TradeOffer = 16,

    /// <summary>Confirm a trade (<c>TradeConfirmCommand</c>).</summary>
    TradeConfirm = 17,

    /// <summary>Cancel a trade (<c>TradeCancelCommand</c>).</summary>
    TradeCancel = 18,

    /// <summary>Spend one stat point (<c>AllocateStatCommand</c>).</summary>
    AllocateStat = 19,

    /// <summary>Talk to or use an entity (<c>InteractCommand</c>).</summary>
    Interact = 20,

    /// <summary>Move units between inventory slots (<c>MoveItemCommand</c>).</summary>
    MoveItem = 21,

    /// <summary>Bind or clear a hotbar position (<c>BindHotbarCommand</c>).</summary>
    BindHotbar = 22,

    /// <summary>Answer or leave an open conversation (<c>DialogueChooseCommand</c>).</summary>
    DialogueChoose = 23,

    /// <summary>Cancel one of your own positive status effects (<c>CancelStatusCommand</c>).</summary>
    CancelStatus = 24,

    /// <summary>Cast a spell.</summary>
    CastSpell = 25,

    /// <summary>Put a spell on the hotbar.</summary>
    BindSpell = 26,

    /// <summary>Use a map event (<c>EventInteractCommand</c>).</summary>
    EventInteract = 27,

    /// <summary>Answer a map event (<c>EventAnswerCommand</c>).</summary>
    EventAnswer = 28,
}
