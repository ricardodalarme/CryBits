using CryBits.Client.Host.World;
using CryBits.Client.Runtime.Events;
using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;

namespace CryBits.Client.Host.Tests;

public sealed class WorldFeedbackTests
{
    private static readonly EntityKey Self = new(new Guid("11111111-1111-1111-1111-111111111111"));
    private static readonly EntityKey Spider = new(new Guid("22222222-2222-2222-2222-222222222222"));

    [Fact]
    public void Hits_and_experience_float_over_their_owner_and_fade()
    {
        var labels = new WorldLabels(default, 16);
        Feedback.Show(labels, ClientEvent.Damage(1, Self, Spider, 12, critical: false), Self);
        Feedback.Show(labels, ClientEvent.Experience(1, Self, 40), Self);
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
    public void A_bitmap_font_gives_its_glyphs()
    {
        var (atlas, page) = BitmapFont.Parse(
            """
            common lineHeight=16 base=13 scaleW=256 scaleH=256 pages=1
            page id=0 file="font_0.png"
            char id=65 x=1 y=2 width=8 height=11 xoffset=0 yoffset=2 xadvance=9 page=0 chnl=15
            """,
            default);

        Assert.Equal("font_0.png", page);
        Assert.Equal(18, atlas.Measure("AA"));
    }
}
