using CryBits.Contracts.Movement.Free;
using CryBits.Core.Math;

namespace CryBits.Gameplay.Server.Tests.Systems.Dialogues;

public sealed class TalkFacingTests
{
    private static readonly WorldPosition From = new(5000, 5000);

    [Theory]
    [InlineData(Direction.Up, 5000, 4000, true)]
    [InlineData(Direction.Down, 5000, 4000, false)]
    [InlineData(Direction.Left, 5000, 4000, false)]
    [InlineData(Direction.Up, 5400, 4000, true)]
    [InlineData(Direction.Right, 6000, 5000, true)]
    [InlineData(Direction.Left, 6000, 5000, false)]
    public void A_character_faces_only_what_is_ahead(Direction facing, int x, int y, bool faces) =>
        Assert.Equal(faces, TalkFacing.Faces(From, facing, new WorldPosition(x, y)));
}
