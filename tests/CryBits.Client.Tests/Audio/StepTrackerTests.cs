using CryBits.Client.Audio;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Client.Tests.Audio;

public sealed class StepTrackerTests
{
    private static readonly MapId Village = new(Guid.Parse("11111111-1111-4111-8111-111111111111"));
    private static readonly MapId Cave = new(Guid.Parse("22222222-2222-4222-8222-222222222222"));

    [Fact]
    public void Standing_still_never_triggers_a_step()
    {
        var steps = new StepTracker();
        Assert.False(steps.Advance(Village, 2048, 2048));
        Assert.False(steps.Advance(Village, 2048, 2048));
        Assert.False(steps.Advance(Village, 2048, 2048));
    }

    [Fact]
    public void Walking_triggers_one_step_per_stride()
    {
        var steps = new StepTracker();
        int x = 2048;
        Assert.False(steps.Advance(Village, x, 2048));

        int triggered = 0;
        for (int i = 0; i < 30; i++)
        {
            x += 128; // 30 * 128 = 3840 units = 5 strides of 768
            if (steps.Advance(Village, x, 2048))
            {
                triggered++;
            }
        }

        Assert.Equal(5, triggered);
    }

    [Fact]
    public void Warping_to_another_map_or_teleporting_resets_without_firing()
    {
        var steps = new StepTracker();
        Assert.False(steps.Advance(Village, 2048, 2048));
        Assert.False(steps.Advance(Village, 2048 + 500, 2048));

        // Large teleport on same map does not fire.
        Assert.False(steps.Advance(Village, 2048 + (5 * WorldUnits.PerTile), 2048));

        // Map warp resets carried distance.
        Assert.False(steps.Advance(Cave, 1024, 1024));
        Assert.False(steps.Advance(Cave, 1024 + 500, 1024));
        Assert.True(steps.Advance(Cave, 1024 + 800, 1024));
    }
}
