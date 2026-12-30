using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Core.Hashing;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;

namespace CryBits.Editor.Tests;

public sealed class CharacterPictureTests
{
    [Fact]
    public void An_uncut_sheet_shows_the_character_standing_and_facing_down()
    {
        // 3 pictures across and the rows up, right, down, left.
        var frame = CharacterPicture.Standing(Asset(AssetKind.SpriteSheet, 96, 128));

        Assert.Equal((0, 64, 32, 32), (frame!.Value.X, frame.Value.Y, frame.Value.Width, frame.Value.Height));
    }

    [Fact]
    public void A_cut_sheet_uses_its_idle_frame_for_down()
    {
        var sheet = new SpriteSheetDefinition(
            SpriteSheetDirections.Four,
            [new SpriteSheetAnimation("idle", [0, 1, 2, 3], loop: true)]
        );
        ImmutableArray<AnimationFrame> frames =
        [
            .. Enumerable.Range(0, 4).Select(i => new AnimationFrame(i * 8, 0, 8, 8, 1)),
        ];

        var frame = CharacterPicture.Standing(Asset(AssetKind.SpriteSheet, 32, 8, frames, sheet));

        Assert.Equal(16, frame!.Value.X);
    }

    [Fact]
    public void A_plain_picture_is_shown_whole() =>
        Assert.Null(CharacterPicture.Standing(Asset(AssetKind.Texture, 96, 128)));

    private static AssetDescriptor Asset(
        AssetKind kind,
        int width,
        int height,
        ImmutableArray<AnimationFrame> frames = default,
        SpriteSheetDefinition? sheet = null
    ) => new(AssetId.New(), kind, ContentHash.From([1]), width, height, 0, 0, 0, frames, sheet);
}
