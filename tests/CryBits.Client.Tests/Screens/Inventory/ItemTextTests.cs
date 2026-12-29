using CryBits.Client.Items;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Localization;
using CryBits.Core.Ids;

namespace CryBits.Client.Tests.Screens.Inventory;

public sealed class ItemTextTests
{
    [Fact]
    public async Task A_tooltip_tells_effects_in_seconds_and_leaves_out_what_is_only_seen()
    {
        await using var fixture = await SocialScreenFixture.StartAsync();
        var item = new ItemDefinition
        {
            Id = new ContentId<ItemDefinition>(Guid.NewGuid()),
            Name = new LocalizationKey("item.test.name"),
            Icon = default,
            Kind = ItemKind.Consumable,
            Stackable = true,
            MaxStack = 1,
            Price = 0,
            Effects =
            [
                new PlayVisualEffect(new ContentId<VisualEffectDefinition>(Guid.NewGuid())),
                new ApplyStatusEffect("haste", 200),
            ],
        };

        var text = ItemText.Describe(fixture.Screens.Context, item, "hint");

        Assert.DoesNotContain("play_visual", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ticks", text, StringComparison.Ordinal);
        Assert.Contains("haste for 6.7 seconds", text.Replace(',', '.'), StringComparison.Ordinal);
    }
}
