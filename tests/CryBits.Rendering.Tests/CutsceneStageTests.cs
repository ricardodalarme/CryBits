using CryBits.Content.Definitions.Cutscenes;
using CryBits.Core.Math;
using CryBits.Rendering.Cutscenes;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Tests;

public sealed class CutsceneStageTests
{
    private static readonly CutsceneDefinition Scene = new()
    {
        Id = new(Guid.Parse("c5ce0000-0000-4000-8000-0000000000d1")),
        Name = new("cutscene.name"),
        Steps =
        [
            new CameraStep
            {
                At = 10,
                Duration = 20,
                Focus = CameraFocus.Tile,
                Tile = new TilePosition(10, 0),
            },
            new CameraStep { At = 50, Duration = 10 },
            new BarsStep { Duration = 10 },
        ],
    };

    [Fact]
    public void The_camera_moves_to_what_a_step_looks_at_and_returns()
    {
        var player = new WorldPosition(0, 512);
        var there = new WorldPosition((10 * 1024) + 512, 512);

        WorldPosition At(double ticks) => CutsceneStage.Camera(Scene, ticks, player, static _ => null);

        Assert.Equal(player, At(5));
        Assert.Equal((player.X + there.X) / 2, At(20).X);
        Assert.Equal(there, At(40));
        Assert.Equal(player, At(60));
    }

    [Fact]
    public void An_actor_walks_turns_and_leaves_and_the_picture_zooms()
    {
        var scene = Scene with
        {
            Steps =
            [
                new AppearStep { Actor = "boss", Tile = new TilePosition(0, 0) },
                new ActorWalkStep
                {
                    At = 10,
                    Duration = 20,
                    Actor = "boss",
                    Tile = new TilePosition(4, 0),
                },
                new ZoomStep
                {
                    At = 10,
                    Duration = 20,
                    Percent = 200,
                },
                new LeaveStep { At = 50, Actor = "boss" },
            ],
        };

        var halfway = Assert.Single(CutsceneStage.Actors(scene, 20));
        var there = Assert.Single(CutsceneStage.Actors(scene, 40));

        Assert.Equal((2 * 1024) + 512, halfway.At.X);
        Assert.True(halfway.Walking);
        Assert.Equal(Direction.Right, halfway.Facing);
        Assert.False(there.Walking);
        Assert.Equal((4 * 1024) + 512, there.At.X);
        Assert.Empty(CutsceneStage.Actors(scene, 50));
        Assert.Equal(150, CutsceneStage.Zoom(scene, 20));
        Assert.Equal(200, CutsceneStage.Zoom(scene, 40));
    }

    [Fact]
    public void Black_bars_slide_in_from_both_sides()
    {
        var list = new DrawListBuilder();

        CutsceneStage.AddCurtains(list, Scene, ticks: 30, width: 1000, height: 1000);

        var bars = list.Build().Commands.OfType<DrawQuad>().ToArray();
        Assert.Equal([0f, 890f], bars.Select(static bar => bar.Destination.Y));
        Assert.All(bars, static bar => Assert.Equal(110f, bar.Destination.Height));
    }
}
