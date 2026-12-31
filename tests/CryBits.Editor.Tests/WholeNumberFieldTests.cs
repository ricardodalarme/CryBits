using Avalonia.Controls;
using CryBits.Content.Definitions;
using CryBits.Editor.Ui.Controls;

namespace CryBits.Editor.Tests;

/// <summary>A number shown in another unit than the one it is stored in.</summary>
public sealed class WholeNumberFieldTests
{
    [Theory]
    [InlineData(FormUnit.None, "45", 45)]
    [InlineData(FormUnit.Ticks, "1.5", 45)]
    [InlineData(FormUnit.Ticks, "1.5 s", 45)]
    [InlineData(FormUnit.Milliseconds, "0.25", 250)]
    [InlineData(FormUnit.PerMille, "12.5", 125)]
    public Task Typed_text_is_stored_in_the_stored_unit(FormUnit counts, string typed, int stored) =>
        AvaloniaTestHost.Run(() =>
        {
            var field = new WholeNumberField { Counts = counts };
            var window = new Window { Content = field };
            window.Show();

            field.Text = typed;
            AvaloniaTestHost.Pump();

            Assert.False(field.IsRejected);
            Assert.Equal(stored, field.Value);
            window.Close();
        });
}
