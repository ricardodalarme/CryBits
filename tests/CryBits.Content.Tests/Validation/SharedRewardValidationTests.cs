using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Localization;
using CryBits.Content.Validation;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Validation;

/// <summary>Warns when a reward meant for one player could be taken by two.</summary>
public sealed class SharedRewardValidationTests
{
    private static readonly ContentId<EventDefinition> Shared = new(Guid.Parse("e0000000-0000-4000-8000-00000000000a"));
    private static readonly GiveItemEffect Reward = new(ValidationTestData.ItemId, 1);
    private static readonly SetVariableEffect Mark = new("looted", VariableScope.World, VariableOperation.Set, 1);

    [Fact]
    public void A_reward_and_its_switch_in_the_first_effects_command_are_fine() =>
        Assert.False(Warns(new SayCommand(new("event.open")), new EffectsCommand([Reward, Mark])));

    [Fact]
    public void A_switch_set_by_another_command_is_reported() =>
        Assert.True(Warns(new EffectsCommand([Reward]), new EffectsCommand([Mark])));

    [Fact]
    public void A_reward_after_an_earlier_effects_command_is_reported() =>
        Assert.True(
            Warns(new EffectsCommand([new DamageEffect(1)]), new WaitCommand(10), new EffectsCommand([Reward, Mark]))
        );

    [Fact]
    public void A_reward_inside_a_branch_that_comes_first_is_fine() =>
        Assert.False(Warns(new IfCommand([], [new EffectsCommand([Reward, Mark])], [])));

    [Fact]
    public void A_private_chest_is_not_reported() =>
        Assert.False(
            Warns(
                new EffectsCommand([Reward]),
                new EffectsCommand([
                    new SetVariableEffect("self.opened", VariableScope.Character, VariableOperation.Set, 1),
                ])
            )
        );

    [Fact]
    public void A_reward_given_by_a_called_event_is_reported() =>
        Assert.True(
            WarnsWith(
                new EventDefinition
                {
                    Id = Shared,
                    Name = new("event.open"),
                    Pages = [new EventPage { Commands = [new EffectsCommand([Reward])] }],
                },
                new CallCommand(Shared),
                new EffectsCommand([Mark])
            )
        );

    [Fact]
    public void A_shop_that_does_not_exist_and_a_walk_with_no_way_are_refused()
    {
        var definition = new EventDefinition
        {
            Id = Shared,
            Name = new("event.open"),
            Pages =
            [
                new EventPage
                {
                    Commands =
                    [
                        new ShopCommand(new(Guid.NewGuid())),
                        new WalkCommand(default, Core.Math.Direction.None, 0),
                    ],
                },
            ],
        };

        var messages = ContentValidator
            .Validate(ValidationTestData.CreateSnapshot(events: [definition]))
            .Diagnostics.Select(static diagnostic => diagnostic.Message)
            .ToList();

        Assert.Contains(messages, static message =>
            message.Contains("opens a shop that does not exist", StringComparison.Ordinal)
        );
        Assert.Contains(messages, static message =>
            message.Contains("walks up, down, left or right", StringComparison.Ordinal)
        );
    }

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, true, true)]
    public void A_repeat_that_keeps_the_player_still_with_no_way_out_is_reported(
        bool held,
        bool breaks,
        bool walks,
        bool warned
    )
    {
        EventCommand inside =
            breaks ? new BreakCommand()
            : walks ? new WalkCommand(default, Core.Math.Direction.Up, 1)
            : new WaitCommand(1);
        var definition = new EventDefinition
        {
            Id = Shared,
            Name = new("event.open"),
            Pages = [new EventPage { HoldsPlayer = held, Commands = [new RepeatCommand([inside])] }],
        };

        var diagnostics = ContentValidator
            .Validate(ValidationTestData.CreateSnapshot(events: [definition]))
            .Diagnostics;

        Assert.Equal(warned, diagnostics.Any(static diagnostic => diagnostic.Code == ValidationCodes.EndlessScene));
    }

    [Theory]
    [InlineData(TitleCommand.MaxLength, false)]
    [InlineData(TitleCommand.MaxLength + 1, true)]
    public void A_title_too_long_to_draw_is_reported(int length, bool warned)
    {
        var definition = new EventDefinition
        {
            Id = Shared,
            Name = new("event.open"),
            Pages = [new EventPage { Commands = [new TitleCommand(new("event.title"))] }],
        };
        var entries = ImmutableDictionary<LocalizationKey, string>.Empty.Add(
            new("event.title"),
            new string('a', length)
        );
        var snapshot = ValidationTestData.CreateSnapshot(
            events: [definition],
            localization: ValidationTestData.CreateLocalization(entries)
        );

        var diagnostics = ContentValidator.Validate(snapshot).Diagnostics;

        Assert.Equal(warned, diagnostics.Any(static diagnostic => diagnostic.Code == ValidationCodes.LongTitle));
    }

    private static bool Warns(params EventCommand[] commands) => WarnsWith(null, commands);

    private static bool WarnsWith(EventDefinition? shared, params EventCommand[] commands)
    {
        var definition = new EventDefinition
        {
            Id = new ContentId<EventDefinition>(Guid.Parse("e0000000-0000-4000-8000-000000000009")),
            Name = new("event.open"),
            Pages =
            [
                new EventPage { Commands = [.. commands] },
                new EventPage { Conditions = [new VariableCondition("looted", VariableScope.World)] },
            ],
        };
        var snapshot = ValidationTestData.CreateSnapshot(events: shared is null ? [definition] : [definition, shared]);

        return ContentValidator
            .Validate(snapshot)
            .Diagnostics.Any(diagnostic => diagnostic.Code == ValidationCodes.UnsafeSharedReward);
    }
}
