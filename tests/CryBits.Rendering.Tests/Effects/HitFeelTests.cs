using CryBits.Rendering.Effects;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Rendering.Tests.Effects;

public sealed class HitFeelTests
{
    private static readonly EntityKey Victim = new(Guid.Parse("11111111-0000-4000-8000-000000000001"));
    private static readonly EntityKey Attacker = new(Guid.Parse("11111111-0000-4000-8000-000000000002"));

    private static readonly VisualEffectDefinition Heavy = new()
    {
        Id = ContentId<VisualEffectDefinition>.New(),
        Name = default,
        HitStopMs = 100,
        PushPixels = 4,
        VictimFlashMs = 200,
    };

    private static HitFeel Struck(bool reduceFlashing = false)
    {
        var feel = new HitFeel { ReduceFlashing = reduceFlashing };
        feel.Strike(Heavy, Victim, new WorldPosition(2048, 1024), Attacker, new WorldPosition(1024, 1024), 32);
        return feel;
    }

    [Fact]
    public void A_hit_stops_both_knocks_the_victim_away_and_flashes_only_them()
    {
        var feel = Struck();

        Assert.Equal([Victim, Attacker], feel.Stopped);
        Assert.Equal((128, 0), feel.Push(Victim));
        Assert.Equal((0, 0), feel.Push(Attacker));
        Assert.Equal(255, feel.FlashOf(Victim));
        Assert.Equal(0, feel.FlashOf(Attacker));
    }

    [Fact]
    public void Everything_ends_by_itself()
    {
        var feel = Struck();

        feel.Advance(0.25);

        Assert.Empty(feel.Stopped);
        Assert.Equal((0, 0), feel.Push(Victim));
        Assert.Equal(0, feel.FlashOf(Victim));
    }

    [Fact]
    public void Reduced_flashing_keeps_the_stop_and_the_push_without_the_flash()
    {
        var feel = Struck(reduceFlashing: true);

        Assert.Equal(0, feel.FlashOf(Victim));
        Assert.NotEmpty(feel.Stopped);
    }
}
