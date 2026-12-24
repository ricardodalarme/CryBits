using CryBits.Client.Screens.Shared;
using CryBits.Content.Definitions;

namespace CryBits.Client.Tests;

/// <summary>What the class picker and the character window tell a player about the sample's classes.</summary>
public sealed class ClassSummaryTests
{
    [Fact]
    public void Picker_leaves_locked_classes_out_and_says_how_a_class_grows()
    {
        var content = StarterGameContentTests.LoadSample();
        var summary = new ClassSummary(content, static (_, fallback) => fallback, static key => key.Value);
        var playable = ClassSummary.Playable(content);
        var paladin = content.Definitions.Classes.Items.Single(static c => c.Locked);
        var knight = content.Definitions.Classes.Items.Single(c => c.Id == paladin.ParentClass);

        Assert.DoesNotContain(paladin, playable);
        Assert.Contains(knight, playable);
        var text = summary.Describe(knight);
        Assert.Contains("Each level: +2 Endurance, +1 Strength", text, StringComparison.Ordinal);
        Assert.Contains("At level 10: " + paladin.Name.Value, text, StringComparison.Ordinal);
        Assert.StartsWith("At level 2: 2x ", summary.NextReward(knight, 1), StringComparison.Ordinal);
        Assert.Contains("full recovery", summary.Gained(knight, 10), StringComparison.Ordinal);
    }
}
