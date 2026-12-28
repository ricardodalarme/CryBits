using CryBits.Gameplay.Shared.Chat;
using CryBits.Contracts.Common;

namespace CryBits.Gameplay.Shared.Tests.Commands;

/// <summary>
/// Verifies that the enums a client and a server exchange keep their numbering. The values travel as
/// wire data, so a renumbering is a protocol break, not a refactor.
/// </summary>
public sealed class CommandEnumStabilityTests
{
    /// <summary><see cref="ChatChannel"/> keeps its audiences with the local audience at zero.</summary>
    [Fact]
    public void Chat_channel_values_are_stable()
    {
        Assert.Equal(0, (int)ChatChannel.Local);
        Assert.Equal(1, (int)ChatChannel.Global);
        Assert.Equal(2, (int)ChatChannel.Party);
        Assert.Equal(3, (int)ChatChannel.Trade);
        Assert.Equal(4, (int)ChatChannel.Private);
        Assert.Equal(5, (int)ChatChannel.System);
        Assert.Equal(6, (int)ChatChannel.Map);
        Assert.Equal(7, Enum.GetValues<ChatChannel>().Length);
    }

    /// <summary><see cref="CommandRejectionReason"/> is append-only: existing values never move.</summary>
    [Fact]
    public void Command_rejection_reason_values_are_stable()
    {
        Assert.Equal(0, (int)CommandRejectionReason.InvalidState);
        Assert.Equal(1, (int)CommandRejectionReason.OutOfRange);
        Assert.Equal(2, (int)CommandRejectionReason.NotVisible);
        Assert.Equal(3, (int)CommandRejectionReason.OutOfRangeTarget);
        Assert.Equal(4, (int)CommandRejectionReason.OnCooldown);
        Assert.Equal(5, (int)CommandRejectionReason.NotEnoughCurrency);
        Assert.Equal(6, (int)CommandRejectionReason.InventoryFull);
        Assert.Equal(7, (int)CommandRejectionReason.ReservationConflict);
        Assert.Equal(8, (int)CommandRejectionReason.RateLimited);
        Assert.Equal(9, (int)CommandRejectionReason.Unauthorized);
        Assert.Equal(10, (int)CommandRejectionReason.UnknownTarget);
        Assert.Equal(11, (int)CommandRejectionReason.InvalidSequence);
        Assert.Equal(12, (int)CommandRejectionReason.InvalidMessage);
        Assert.Equal(13, (int)CommandRejectionReason.RequirementNotMet);
        Assert.Equal(14, (int)CommandRejectionReason.SafeArea);
        Assert.Equal(15, (int)CommandRejectionReason.TargetProtected);
        Assert.Equal(16, (int)CommandRejectionReason.SameParty);
        Assert.Equal(17, (int)CommandRejectionReason.InCombat);
        Assert.Equal(18, (int)CommandRejectionReason.NotYourLoot);
        Assert.Equal(19, (int)CommandRejectionReason.ShopClosed);
        Assert.Equal(20, (int)CommandRejectionReason.StatusPrevented);
        Assert.Equal(21, (int)CommandRejectionReason.RewardWaiting);
        Assert.Equal(22, (int)CommandRejectionReason.UnknownSpell);
        Assert.Equal(23, (int)CommandRejectionReason.NotEnoughMana);
        Assert.Equal(24, (int)CommandRejectionReason.MissingCostItem);
        Assert.Equal(25, (int)CommandRejectionReason.AlreadyCasting);
        Assert.Equal(26, (int)CommandRejectionReason.Busy);
        Assert.Equal(27, (int)CommandRejectionReason.Custom);
        Assert.Equal(28, (int)CommandRejectionReason.Muted);
        Assert.Equal(29, (int)CommandRejectionReason.BankInUse);
        Assert.Equal(30, (int)CommandRejectionReason.BankRefused);
        Assert.Equal(31, (int)CommandRejectionReason.Trading);
        Assert.Equal(32, (int)CommandRejectionReason.BankFull);
        Assert.Equal(33, (int)CommandRejectionReason.BankBound);
        Assert.Equal(34, (int)CommandRejectionReason.GestureLocked);
        Assert.Equal(35, (int)CommandRejectionReason.MissingIngredients);
        Assert.Equal(36, (int)CommandRejectionReason.MissingTool);
        Assert.Equal(37, (int)CommandRejectionReason.SpotEmpty);
        Assert.Equal(38, (int)CommandRejectionReason.SpotInUse);
        Assert.Equal(39, (int)CommandRejectionReason.Moved);
        Assert.Equal(40, (int)CommandRejectionReason.Attacked);
        Assert.Equal(41, (int)CommandRejectionReason.Occupied);
        Assert.Equal(42, (int)CommandRejectionReason.ProfessionTooLow);
        Assert.Equal(43, (int)CommandRejectionReason.AlreadyKnown);
        Assert.Equal(44, (int)CommandRejectionReason.TrapLimit);
        Assert.Equal(45, (int)CommandRejectionReason.SummonLimit);
        Assert.Equal(46, Enum.GetValues<CommandRejectionReason>().Length);
    }

    /// <summary>The reasons stay distinct, so no two causes share one wire value.</summary>
    [Fact]
    public void Command_rejection_reasons_are_distinct()
    {
        var reasons = Enum.GetValues<CommandRejectionReason>();

        Assert.Equal(reasons.Length, reasons.Distinct().Count());
        Assert.Equal(reasons.Length, reasons.Select(reason => (int)reason).Distinct().Count());
    }

    /// <summary>The zero value is the smallest audience, not an undefined channel.</summary>
    [Fact]
    public void The_default_channel_is_the_local_audience()
    {
        Assert.Equal(ChatChannel.Local, default(ChatChannel));
    }
}
