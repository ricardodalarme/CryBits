using System.Text.Json;
using CryBits.Contracts.Common;

namespace CryBits.Client.Screens.Shared;

/// <summary>What the player is told when the server refuses a request.</summary>
public static class Refusals
{
    /// <summary>What to tell the player about a refused request, or <see langword="null"/> to stay quiet.</summary>
    /// <param name="reason">Why the server refused.</param>
    public static string? Refusal(CommandRejectionReason reason) => RefusalFallback(reason);

    /// <summary>The localized words for a refused request, or <see langword="null"/> to stay quiet.</summary>
    public static string? Text(ScreenTexts texts, CommandRejectionReason reason) =>
        Key(reason) is { } key ? texts.Local(key, RefusalFallback(reason)!) : null;

    /// <summary>The localization key for a refused request, or <see langword="null"/> when it stays quiet.</summary>
    /// <param name="reason">Why the server refused.</param>
    /// <returns>The <c>ui.refusal.</c> key, or <see langword="null"/>.</returns>
    public static string? Key(CommandRejectionReason reason) =>
        RefusalFallback(reason) is null
            ? null
            : "ui.refusal." + JsonNamingPolicy.SnakeCaseLower.ConvertName(reason.ToString());

    private static string? RefusalFallback(CommandRejectionReason reason) =>
        reason switch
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
            CommandRejectionReason.RequirementNotMet => "You do not meet the requirements.",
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
            CommandRejectionReason.Muted => "You are muted and cannot chat.",
            CommandRejectionReason.BankInUse => "Another of your characters is using the bank.",
            CommandRejectionReason.BankRefused => "The bank does not take that item.",
            CommandRejectionReason.Trading => "Not while you are trading.",
            CommandRejectionReason.BankFull => "The bank has no room for that.",
            CommandRejectionReason.BankBound => "That item stays with this character.",
            CommandRejectionReason.GestureLocked => "You have not earned that gesture yet.",
            CommandRejectionReason.MissingIngredients => "You do not have the materials for that.",
            CommandRejectionReason.MissingTool => "You do not have the tool for that.",
            CommandRejectionReason.Moved => "You moved, so you stopped.",
            CommandRejectionReason.Attacked => "You were hit, so you stopped.",
            CommandRejectionReason.ProfessionTooLow => "Your profession level is too low for that.",
            CommandRejectionReason.Occupied => "You are doing something else now.",
            CommandRejectionReason.SpotEmpty => "There is nothing left here yet.",
            CommandRejectionReason.SpotInUse => "Someone else is using that.",
            CommandRejectionReason.AlreadyKnown => "You already know that.",
            CommandRejectionReason.TrapLimit => "You have already placed as many traps of that kind as you can.",
            CommandRejectionReason.SummonLimit => "You already have as many summons of that kind as you can.",
            _ => null,
        };
}
