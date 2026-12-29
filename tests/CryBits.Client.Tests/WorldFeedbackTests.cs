using CryBits.Client.Combat;
using CryBits.Client.Progression;
using CryBits.Client.Screens;
using CryBits.Client.World;
using CryBits.Contracts.Commands;
using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;

namespace CryBits.Client.Tests;

public sealed class WorldFeedbackTests
{
    private static readonly EntityKey Self = new(new Guid("11111111-1111-1111-1111-111111111111"));
    private static readonly EntityKey Spider = new(new Guid("22222222-2222-2222-2222-222222222222"));

    [Fact]
    public void Hits_and_experience_float_over_their_owner_and_fade()
    {
        var labels = new WorldLabels(default, 16);
        Feedback.Show(labels, DamageRaised.Create(1, Self, Spider, 12, critical: false), Self);
        Feedback.Show(labels, ExperienceRaised.Create(1, Self, 40), Self);
        LabelSubject[] subjects =
        [
            new(Spider, 100, 80, "Spider", new Rgba(255, 0, 0, 255), 0.5),
            new(Self, 50, 80, "Ana", new Rgba(0, 255, 0, 255), null),
        ];

        var texts = labels.Build(subjects).Items.OfType<DrawText>().Select(t => t.Text).Distinct().ToArray();

        Assert.Equal(["Spider", "Ana", "12", "+40 XP"], texts);
        Assert.Equal(2, labels.Build(subjects).Items.OfType<DrawQuad>().Count());
        labels.Update(2);
        Assert.Equal(0, labels.Floating);
    }

    [Fact]
    public void A_critical_hit_is_announced_with_an_exclamation_mark()
    {
        var labels = new WorldLabels(default, 16);
        Feedback.Show(labels, DamageRaised.Create(1, Self, Spider, 27, critical: true), Self);

        string[] texts =
        [
            .. labels
                .Build([new(Spider, 100, 80, string.Empty, new Rgba(255, 255, 255, 255), null)])
                .Items.OfType<DrawText>()
                .Select(t => t.Text),
        ];

        Assert.Contains("27!", texts);
    }

    [Fact]
    public void Names_close_together_do_not_print_over_each_other()
    {
        var labels = new WorldLabels(default, 16);
        var white = new Rgba(255, 255, 255, 255);

        var rows = labels
            .Build([new(Self, 100, 80, "Fang", white, null), new(Spider, 110, 80, "Potion", white, null)])
            .Items.OfType<DrawText>()
            .GroupBy(t => t.Text)
            .Select(g => g.Min(t => t.Position.Y))
            .ToArray();

        Assert.True(Math.Abs(rows[0] - rows[1]) >= 16);
    }

    [Fact]
    public void A_refusal_the_player_can_act_on_is_explained()
    {
        Assert.Equal("Too far away.", Refusals.Refusal(CommandRejectionReason.OutOfRangeTarget));
        Assert.Equal("Wait a moment before doing that again.", Refusals.Refusal(CommandRejectionReason.OnCooldown));
    }

    [Fact]
    public void A_bitmap_font_gives_its_glyphs()
    {
        var (atlas, page) = BitmapFont.Parse(
            """
            common lineHeight=16 base=13 scaleW=256 scaleH=256 pages=1
            page id=0 file="font_0.png"
            char id=65 x=1 y=2 width=8 height=11 xoffset=0 yoffset=2 xadvance=9 page=0 chnl=15
            """,
            default
        );

        Assert.Equal("font_0.png", page);
        Assert.Equal(18, atlas.Measure("AA"));
    }
}
