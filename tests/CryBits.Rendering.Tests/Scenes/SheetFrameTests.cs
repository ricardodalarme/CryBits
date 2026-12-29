using CryBits.Content.Assets;
using CryBits.Contracts.Modules;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;
using CryBits.Rendering.Map;
using CryBits.Rendering.Scenes;
using CryBits.Rendering.Views;

namespace CryBits.Rendering.Tests.Scenes;

public sealed class SheetFrameTests
{
    [Theory]
    [InlineData(Direction.Up, 0)]
    [InlineData(Direction.Right, 32)]
    [InlineData(Direction.Down, 64)]
    [InlineData(Direction.Left, 96)]
    public void A_standing_character_shows_the_first_frame_of_its_facing_row(Direction facing, int row)
    {
        var sprite = AssetId.New();
        var assets = new AssetCatalog([
            new AssetDescriptor(sprite, AssetKind.SpriteSheet, ContentHash.FromUtf8("sheet"), 96, 128, 0, 0, 0, []),
        ]);
        var replica = new ReplicaWorld();
        replica.Apply(
            new ReplicaSnapshot(
                serverTick: 1,
                snapshotSequence: 1,
                baselineSequence: 0,
                ackInputSequence: 0,
                keyframe: true,
                [
                    new ReplicaSpawn(
                        new WireEntityId(1),
                        EntityKey.New(),
                        EntityKind.Player,
                        ReplicaSets.Of(
                            new PositionView(default, new WorldPosition(1024, 1024), facing),
                            new AppearanceView(sprite, 0, 0, 0, 0),
                            null
                        )
                    ),
                ],
                updates: [],
                despawns: []
            )
        );

        var frame = new SceneBuilder(new MapSceneBuilder(assets), assets).Build(
            new SceneBuildRequest
            {
                Map = SceneFixture.Map(new MapId(Guid.NewGuid()), new ChunkCoord(0, 0)),
                Revision = default,
                Camera = new CameraView(0, 0, 1, 32, 320, 320),
                Replica = replica,
            }
        );

        var draw = Assert.Single(frame.DrawList.Commands.OfType<DrawSprite>(), command => command.Asset == sprite);
        Assert.Equal(new RectF(0, row, 32, 32), draw.Source);
        Assert.Equal(1024, draw.Destination.Width);
    }

    [Fact]
    public void An_unresolvable_sheet_is_not_drawn_as_the_whole_sheet()
    {
        var sprite = AssetId.New();
        var assets = new AssetCatalog([
            new AssetDescriptor(
                sprite,
                AssetKind.SpriteSheet,
                ContentHash.FromUtf8("bad-sheet"),
                100,
                100,
                0,
                0,
                0,
                []
            ),
        ]);
        var replica = new ReplicaWorld();
        replica.Apply(
            new ReplicaSnapshot(
                serverTick: 1,
                snapshotSequence: 1,
                baselineSequence: 0,
                ackInputSequence: 0,
                keyframe: true,
                [
                    new ReplicaSpawn(
                        new WireEntityId(1),
                        EntityKey.New(),
                        EntityKind.Player,
                        ReplicaSets.Of(
                            new PositionView(default, new WorldPosition(1024, 1024), Direction.Down),
                            new AppearanceView(sprite, 0, 0, 0, 0),
                            null
                        )
                    ),
                ],
                updates: [],
                despawns: []
            )
        );

        var frame = new SceneBuilder(new MapSceneBuilder(assets), assets).Build(
            new SceneBuildRequest
            {
                Map = SceneFixture.Map(new MapId(Guid.NewGuid()), new ChunkCoord(0, 0)),
                Revision = default,
                Camera = new CameraView(0, 0, 1, 32, 320, 320),
                Replica = replica,
            }
        );

        Assert.DoesNotContain(frame.DrawList.Commands.OfType<DrawSprite>(), command => command.Asset == sprite);
    }

    [Fact]
    public void A_flashing_character_is_drawn_again_added_on_top()
    {
        var sprite = AssetId.New();
        var assets = new AssetCatalog([
            new AssetDescriptor(sprite, AssetKind.SpriteSheet, ContentHash.FromUtf8("sheet"), 96, 128, 0, 0, 0, []),
        ]);
        var replica = SceneFixture.Replica(SceneFixture.Spawn(1, SceneFixture.KeyA, EntityKind.Player, 1, 1, sprite));

        var frame = new SceneBuilder(new MapSceneBuilder(assets), assets).Build(
            new SceneBuildRequest
            {
                Map = SceneFixture.Map(new MapId(Guid.NewGuid()), new ChunkCoord(0, 0)),
                Revision = default,
                Camera = new CameraView(0, 0, 1, 32, 320, 320),
                Replica = replica,
                Flash = static _ => 200,
            }
        );

        var draws = frame.DrawList.Commands.OfType<DrawSprite>().Where(command => command.Asset == sprite).ToArray();
        Assert.Equal(2, draws.Length);
        Assert.Equal((true, (byte)200), (draws[1].Additive, draws[1].Tint.A));
    }
}
