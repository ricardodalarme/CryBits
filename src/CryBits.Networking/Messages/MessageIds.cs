namespace CryBits.Networking.Messages;

/// <summary>
/// The wire number of every engine message. Append only and never reused: a peer of another build must still
/// read <c>ClientHello</c> and <c>ProtocolError</c>. A new message also needs a line in <see cref="MessageRegistry"/>.
/// </summary>
public static class MessageIds
{
    public const ushort ClientHello = 1;
    public const ushort ServerHello = 2;
    public const ushort Authenticate = 3;
    public const ushort AuthResult = 4;
    public const ushort SelectCharacter = 5;
    public const ushort ContentManifest = 6;
    public const ushort ZoneReady = 7;
    public const ushort ProtocolError = 8;
    public const ushort KeyframeRequest = 9;
    public const ushort KeyframeResponse = 10;
    public const ushort Move = 11;
    public const ushort Attack = 12;
    public const ushort UseItem = 13;
    public const ushort UseHotbar = 14;
    public const ushort Equip = 15;
    public const ushort Unequip = 16;
    public const ushort DropItem = 17;
    public const ushort PickupItem = 18;
    public const ushort ShopBuy = 19;
    public const ushort ShopSell = 20;
    public const ushort Chat = 21;
    // 22 was a client warp request; retired without reuse.
    public const ushort PartyInvite = 23;
    public const ushort PartyAccept = 24;
    public const ushort PartyLeave = 25;
    public const ushort TradeInvite = 26;
    public const ushort TradeOffer = 27;
    public const ushort TradeConfirm = 28;
    public const ushort TradeCancel = 29;
    public const ushort ChatMessage = 30;
    public const ushort DamageDealt = 31;
    public const ushort EntityDied = 32;
    public const ushort EntityRespawned = 33;
    public const ushort ExperienceAwarded = 34;
    public const ushort LevelUp = 35;
    public const ushort CommandRejected = 36;
    public const ushort ItemUsed = 37;
    public const ushort ItemEquipped = 38;
    public const ushort ItemUnequipped = 39;
    public const ushort ItemDropped = 40;
    public const ushort ItemPickedUp = 41;
    public const ushort ShopPurchase = 42;
    public const ushort ShopSale = 43;
    public const ushort PartyChanged = 44;
    public const ushort TradeCommitted = 45;
    public const ushort AllocateStat = 46;
    public const ushort Interact = 47;
    public const ushort ShopOpened = 48;
    public const ushort ShopClosed = 49;
    public const ushort MoveItem = 50;
    public const ushort BindHotbar = 51;
    public const ushort DialogueShown = 52;
    public const ushort DialogueClosed = 53;
    public const ushort DialogueChoose = 54;
    public const ushort PartyRoster = 55;
    public const ushort TradeUpdated = 56;
    public const ushort CancelStatus = 57;

    /// <summary>Cast a spell.</summary>
    public const ushort CastSpell = 58;

    /// <summary>Put a spell on the hotbar.</summary>
    public const ushort BindSpell = 59;

    /// <summary>A spell was started, cast, interrupted or learned.</summary>
    public const ushort SpellNotice = 60;

    /// <summary>Use a map event.</summary>
    public const ushort EventInteract = 61;

    /// <summary>Answer a map event.</summary>
    public const ushort EventAnswer = 62;

    public const ushort EventCue = 63;

    /// <summary>Show a visual effect.</summary>
    public const ushort VisualCue = 64;
    public const ushort Register = 100;
    public const ushort RegisterResult = 101;
    public const ushort CreateCharacter = 102;
    public const ushort DeleteCharacter = 103;
    public const ushort CharacterList = 104;
    public const ushort SnapshotAck = 105;
    public const ushort ModuleCommand = 106;
    public const ushort ModuleEvent = 107;
    public const ushort RequestPasswordReset = 108;
    public const ushort PasswordResetRequested = 109;
    public const ushort ResetPassword = 110;
    public const ushort ChangePassword = 111;
    public const ushort DeleteAccount = 112;
    public const ushort DeleteAccountWithToken = 113;
    public const ushort AccountActionResult = 114;
    public const ushort AdminCommandRequest = 115;
    public const ushort AdminCommandResult = 116;
    public const ushort LoginHello = 117;
    public const ushort LoginResult = 118;
    public const ushort AccountActionAuthenticate = 119;
    public const ushort AccountActionAuthenticated = 120;

    /// <summary>The marks of the player's map.</summary>
    public const ushort MapMarks = 121;

    /// <summary>What a character has explored of its map.</summary>
    public const ushort MapExplored = 122;
}
