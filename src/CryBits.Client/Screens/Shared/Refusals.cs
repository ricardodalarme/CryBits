using CryBits.Contracts.Commands;

namespace CryBits.Client.Screens.Shared;

/// <summary>What the player is told when the server refuses a request.</summary>
public static class Refusals
{
    /// <summary>What to tell the player about a refused request, or <see langword="null"/> to stay quiet.</summary>
    /// <param name="reason">Why the server refused.</param>
    public static string? Refusal(CommandRejectionReason reason) => RefusalFallback(reason);

    /// <summary>The localized words for a refused request, or <see langword="null"/> to stay quiet.</summary>
    public static string? Text(ScreenTexts texts, CommandRejectionReason reason) =>
        RefusalKey(reason) is { } key ? texts.Local(key, RefusalFallback(reason)!) : null;

    private static string? RefusalKey(CommandRejectionReason reason) => reason switch
    {
        CommandRejectionReason.OutOfRangeTarget => "ui.refusal.out_of_range_target",
        CommandRejectionReason.NotVisible => "ui.refusal.not_visible",
        CommandRejectionReason.NotEnoughCurrency => "ui.refusal.not_enough_currency",
        CommandRejectionReason.InventoryFull => "ui.refusal.inventory_full",
        CommandRejectionReason.OutOfRange => "ui.refusal.out_of_range",
        CommandRejectionReason.InvalidState => "ui.refusal.invalid_state",
        CommandRejectionReason.ReservationConflict => "ui.refusal.reservation_conflict",
        CommandRejectionReason.OnCooldown => "ui.refusal.on_cooldown",
        CommandRejectionReason.RateLimited => "ui.refusal.rate_limited",
        CommandRejectionReason.Unauthorized => "ui.refusal.unauthorized",
        CommandRejectionReason.UnknownTarget => "ui.refusal.unknown_target",
        CommandRejectionReason.RequirementNotMet => "ui.refusal.requirement_not_met",
        CommandRejectionReason.SafeArea => "ui.refusal.safe_area",
        CommandRejectionReason.TargetProtected => "ui.refusal.target_protected",
        CommandRejectionReason.SameParty => "ui.refusal.same_party",
        CommandRejectionReason.InCombat => "ui.refusal.in_combat",
        CommandRejectionReason.NotYourLoot => "ui.refusal.not_your_loot",
        CommandRejectionReason.ShopClosed => "ui.refusal.shop_closed",
        CommandRejectionReason.StatusPrevented => "ui.refusal.status_prevented",
        CommandRejectionReason.RewardWaiting => "ui.refusal.reward_waiting",
        CommandRejectionReason.AlreadyCasting => "ui.refusal.already_casting",
        CommandRejectionReason.Busy => "ui.refusal.busy",
        CommandRejectionReason.InvalidMessage => "ui.refusal.invalid_message",
        CommandRejectionReason.MissingCostItem => "ui.refusal.missing_cost_item",
        CommandRejectionReason.NotEnoughMana => "ui.refusal.not_enough_mana",
        CommandRejectionReason.UnknownSpell => "ui.refusal.unknown_spell",
        _ => null,
    };

    private static string? RefusalFallback(CommandRejectionReason reason) => reason switch
    {
        CommandRejectionReason.OutOfRangeTarget => "Too far away.",
        CommandRejectionReason.NotVisible => "You cannot see that.",
        CommandRejectionReason.NotEnoughCurrency => "Not enough gold.",
        CommandRejectionReason.InventoryFull => "Your bag is full.",
        CommandRejectionReason.OutOfRange => "That slot is not there.",
        CommandRejectionReason.InvalidState => "You cannot do that now.",
        CommandRejectionReason.ReservationConflict => "That slot is reserved by a trade.",
        CommandRejectionReason.OnCooldown => "Wait a moment before doing that again.",
        CommandRejectionReason.RateLimited => "Too fast. Wait a moment.",
        CommandRejectionReason.Unauthorized => "You cannot do that.",
        CommandRejectionReason.UnknownTarget => "That is no longer there.",
        CommandRejectionReason.RequirementNotMet => "Your level or stats do not meet what a slot needs.",
        CommandRejectionReason.SafeArea => "Players cannot fight here.",
        CommandRejectionReason.TargetProtected => "That player is protected right now.",
        CommandRejectionReason.SameParty => "You cannot hurt your own party.",
        CommandRejectionReason.InCombat => "Not while you are in combat.",
        CommandRejectionReason.NotYourLoot => "That is not yours yet.",
        CommandRejectionReason.ShopClosed => "The shop is closed at this hour.",
        CommandRejectionReason.StatusPrevented => "A status effect prevents that right now.",
        CommandRejectionReason.RewardWaiting => "Make room in your bag to receive your level reward.",
        CommandRejectionReason.AlreadyCasting => "You are already casting.",
        CommandRejectionReason.Busy => "Someone else is using it.",
        CommandRejectionReason.InvalidMessage => "That was not understood. /help lists the commands.",
        CommandRejectionReason.MissingCostItem => "You lack what that spell costs.",
        CommandRejectionReason.NotEnoughMana => "Not enough mana.",
        CommandRejectionReason.UnknownSpell => "You do not know that spell.",
        _ => null,
    };
}
