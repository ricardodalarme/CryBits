namespace CryBits.Contracts.Common;

/// <summary>
/// The stable reason a command was rejected.
/// </summary>
/// <remarks>
/// The value travels in a <see cref="CryBits.Contracts.Common.CommandRejectedEvent"/> so a
/// client can explain the rejection
/// without parsing text. Values are wire data: never renumber an existing member, only append.
/// </remarks>
public enum CommandRejectionReason
{
    /// <summary>The acting entity is not in a state that permits the command.</summary>
    InvalidState = 0,

    /// <summary>A coordinate, slot, or other value is outside the permitted range.</summary>
    OutOfRange = 1,

    /// <summary>The target is not visible to the acting entity.</summary>
    NotVisible = 2,

    /// <summary>The target is visible but beyond the range of the action, or the actor does not face what it uses.</summary>
    OutOfRangeTarget = 3,

    /// <summary>The action is still on cooldown.</summary>
    OnCooldown = 4,

    /// <summary>The acting entity does not have enough currency.</summary>
    NotEnoughCurrency = 5,

    /// <summary>The inventory has no room for the result.</summary>
    InventoryFull = 6,

    /// <summary>A reserved inventory slot or trade offer conflicts with the command.</summary>
    ReservationConflict = 7,

    /// <summary>The command arrived faster than the session's rate limit allows.</summary>
    RateLimited = 8,

    /// <summary>The session does not own the acting entity or may not use the action.</summary>
    Unauthorized = 9,

    /// <summary>The target identity does not resolve to a live entity.</summary>
    UnknownTarget = 10,

    /// <summary>The client sequence is zero or not monotonic.</summary>
    InvalidSequence = 11,

    /// <summary>The message body is unusable: empty, whitespace, or otherwise unfilterable text.</summary>
    InvalidMessage = 12,

    /// <summary>
    /// A level or stat requirement of an equipment slot is not met, or the change would leave a worn item
    /// in a slot whose requirement it no longer meets.
    /// </summary>
    RequirementNotMet = 13,

    /// <summary>Players cannot hurt each other at this place.</summary>
    SafeArea = 14,

    /// <summary>One of the two players is protected from player combat, by level or for a moment.</summary>
    TargetProtected = 15,

    /// <summary>The target is in the attacker's party.</summary>
    SameParty = 16,

    /// <summary>The action is not allowed while in combat.</summary>
    InCombat = 17,

    /// <summary>The item on the ground still belongs to someone else.</summary>
    NotYourLoot = 18,

    /// <summary>The shop is closed at this time of the day.</summary>
    ShopClosed = 19,

    /// <summary>An active status effect prevents this action (e.g. stunned, silenced, disarmed).</summary>
    StatusPrevented = 20,

    /// <summary>A level reward does not fit in the bag and waits until there is room.</summary>
    RewardWaiting = 21,

    /// <summary>The spell is not known.</summary>
    UnknownSpell = 22,

    /// <summary>The caster lacks mana or health.</summary>
    NotEnoughMana = 23,

    /// <summary>The caster lacks the item the spell spends.</summary>
    MissingCostItem = 24,

    /// <summary>The caster is already preparing a spell.</summary>
    AlreadyCasting = 25,

    /// <summary>Another player is using it.</summary>
    Busy = 26,

    /// <summary>A game's own refusal, named by <see cref="CommandRejectedEvent.Text"/>.</summary>
    Custom = 27,

    /// <summary>The player was muted and may not chat.</summary>
    Muted = 28,

    /// <summary>Another character of the account is using the bank.</summary>
    BankInUse = 29,

    /// <summary>The item cannot be put in a bank.</summary>
    BankRefused = 30,

    /// <summary>Not possible during a trade.</summary>
    Trading = 31,

    /// <summary>The bank has no room.</summary>
    BankFull = 32,

    /// <summary>The item stays with its character.</summary>
    BankBound = 33,

    /// <summary>The player has not found or earned that gesture.</summary>
    GestureLocked = 34,

    /// <summary>The bag does not hold what a recipe uses up.</summary>
    MissingIngredients = 35,

    /// <summary>A recipe needs a tool the player does not have.</summary>
    MissingTool = 36,

    /// <summary>A gathering spot has nothing left for now.</summary>
    SpotEmpty = 37,

    /// <summary>Another player is gathering from the spot.</summary>
    SpotInUse = 38,

    /// <summary>What was being made or gathered ended because the player moved.</summary>
    Moved = 39,

    /// <summary>What was being made or gathered ended because the player was hit.</summary>
    Attacked = 40,

    /// <summary>The player is doing something else: making, gathering, fighting or casting.</summary>
    Occupied = 41,

    /// <summary>The character's level in a profession is too low.</summary>
    ProfessionTooLow = 42,

    /// <summary>A lesson teaches what the player already knows.</summary>
    AlreadyKnown = 43,

    /// <summary>The caster already owns the most live traps of that kind.</summary>
    TrapLimit = 44,

    /// <summary>The caster already owns the most live summons of that kind.</summary>
    SummonLimit = 45,
}
