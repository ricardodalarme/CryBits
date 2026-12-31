using Avalonia.Controls;
using CryBits.Content.Definitions;
using CryBits.Editor.Ui.Controls;

namespace CryBits.Editor.Tests;

/// <summary>A whole-number field refuses what it cannot hold, in every unit.</summary>
public sealed class WholeNumberFieldTests
{
    [Theory]
    [InlineData(FormUnit.None)]
    [InlineData(FormUnit.Ticks)]
    [InlineData(FormUnit.PerMille)]
    [InlineData(FormUnit.Speed)]
    public Task A_number_too_long_to_hold_is_refused(FormUnit unit) =>
        AvaloniaTestHost.RunAsync(() =>
        {
            var field = new WholeNumberField { Counts = unit, Value = 5 };
            var window = new Window { Content = field };
            window.Show();
            AvaloniaTestHost.Pump();

            field.Text = "99999999999999999999999999999999";
            AvaloniaTestHost.Pump();

            Assert.True(field.IsRejected);
            Assert.Equal(5, field.Value);
            window.Close();
            return Task.CompletedTask;
        });
}
