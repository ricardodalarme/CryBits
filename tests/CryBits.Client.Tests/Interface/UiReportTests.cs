using CryBits.Client.Interface;

namespace CryBits.Client.Tests.Interface;

public sealed class UiReportTests
{
    private static UiNode Button(string name, int x, int y, int width = 40, int height = 40) =>
        new(name, "Button", string.Empty, x, y, width, height);

    private static UiNode Window(string name, int x, int y, int width, int height, params UiNode[] inside) =>
        new(name, UiNode.Group, string.Empty, x, y, width, height)
        {
            Children = [new(name + "Back", UiNode.Backdrop, string.Empty, x, y, width, height), .. inside],
        };

    [Fact]
    public void Slots_that_run_diagonally_out_of_their_window_are_reported()
    {
        var window = Window("Bag", 0, 0, 100, 100, Button("Slots:0", 10, 10), Button("Slots:1", 70, 70));

        var problem = Assert.Single(UiReport.Problems([window], 800, 600));

        Assert.Equal("Slots:1 spills out of Bag", problem);
    }

    [Fact]
    public void A_text_printed_over_a_button_is_reported_with_both_names()
    {
        var hint = new UiNode("Hint", "Text", "Drag items here", 20, 20, 100, 16);

        var problem = Assert.Single(UiReport.Problems([Button("Slot", 10, 10), hint], 800, 600));

        Assert.Equal("Slot overlaps Hint \"Drag items here\"", problem);
    }

    [Fact]
    public void Overlapping_windows_are_reported_once_and_off_screen_widgets_by_name()
    {
        var first = Window("Bag", 0, 0, 200, 200, Button("A", 120, 120));
        var second = Window("Gear", 100, 100, 200, 200, Button("B", 130, 130));

        Assert.Equal(["Bag and Gear overlap"], UiReport.Problems([first, second], 800, 600));
        Assert.Equal(["Far is partly outside the window"], UiReport.Problems([Button("Far", 780, 0)], 800, 600));
    }

    [Fact]
    public void Bars_under_their_captions_and_touching_widgets_are_fine()
    {
        var bar = new UiNode("Health", "ProgressBar", "100%", 0, 0, 100, 20);
        var caption = new UiNode("HealthText", "Text", "Health", 4, 2, 50, 16);

        Assert.Empty(UiReport.Problems([bar, caption, Button("A", 0, 40), Button("B", 40, 40)], 800, 600));
    }

    [Fact]
    public void The_listing_names_what_commands_can_target()
    {
        var text = UiReport.Describe([Window("Bag", 0, 0, 100, 100, Button("Slots:0", 10, 10))]);

        Assert.Contains("Button Slots:0 at 10,10 40x40", text, StringComparison.Ordinal);
        Assert.DoesNotContain("BagBack", text, StringComparison.Ordinal);
    }
}
