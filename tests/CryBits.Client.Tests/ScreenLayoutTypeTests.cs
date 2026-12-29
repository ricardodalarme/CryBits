using System.Text.Json;

namespace CryBits.Client.Tests;

public sealed class ScreenLayoutTypeTests
{
    // Gum throws while building a screen whose layout unit is declared as a plain number.
    [Theory]
    [MemberData(nameof(ScreenFileTests.Screens), MemberType = typeof(ScreenFileTests))]
    public void Layout_units_and_origins_are_declared_with_their_own_types(string screen)
    {
        using var file = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(StarterGameContentTests.SampleRoot(), "ui", "Screens", screen + ".gusj"))
        );
        var wrong = file
            .RootElement.GetProperty("States")[0]
            .GetProperty("Variables")
            .EnumerateArray()
            .Where(variable =>
                variable.GetProperty("Name").GetString()!.Split('.')[^1]
                    is "XUnits"
                        or "YUnits"
                        or "WidthUnits"
                        or "HeightUnits"
                        or "XOrigin"
                        or "YOrigin"
                && variable.GetProperty("Type").GetString() == "int"
            )
            .Select(variable => variable.GetProperty("Name").GetString());

        Assert.Empty(wrong);
    }
}
