using CryBits.Client.Maps;

namespace CryBits.Client.Tests.Screens.Minimap;

public sealed class MapLabelsTests
{
    [Fact]
    public void Names_that_would_overlap_take_the_nearest_free_line()
    {
        var taken = new List<(float X, float Y, float Width, float Height)>();

        float first = MapLabels.Place(taken, 10, 50, 60, 14, pictureHeight: 200);
        float second = MapLabels.Place(taken, 30, 52, 60, 14, pictureHeight: 200);
        float third = MapLabels.Place(taken, 20, 50, 60, 14, pictureHeight: 200);
        float apart = MapLabels.Place(taken, 200, 50, 60, 14, pictureHeight: 200);
        float low = MapLabels.Place(taken, 10, 400, 60, 14, pictureHeight: 200);

        Assert.Equal(50, first);
        Assert.Equal(66, second);
        Assert.Equal(36, third);
        Assert.Equal(50, apart);
        Assert.Equal(186, low);
    }
}
