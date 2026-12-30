using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CryBits.Editor.Ui.Timeline;

namespace CryBits.Editor.Tests;

/// <summary>Clips sit where their times say, and ones that overlap take different rows.</summary>
public sealed class TimelineTests
{
    private static TimelineClip Clip(string name, double start, double length) =>
        new(name, name, start, length, "", TimelineTone.Neutral, false, new(() => { }));

    [Fact]
    public void Clips_that_would_cover_each_other_take_different_rows()
    {
        var track = TimelineTrack.Packed("Actors", [Clip("a", 0, 50), Clip("b", 20, 50), Clip("c", 60, 0)], 10);

        Assert.Equal(new[] { 0, 1, 0 }, track.Clips.Select(static clip => clip.Lane));
    }

    [Fact]
    public Task A_clip_is_as_far_along_as_its_start_and_clicking_the_ruler_seeks() =>
        AvaloniaTestHost.RunAsync(() =>
        {
            double sought = -1;
            var timeline = new TimelineViewModel(time => sought = time);
            timeline.Show([TimelineTrack.Packed("Actors", [Clip("walk", 50, 25)], 1)], 100, static t => $"{t}");
            var window = new Window
            {
                Content = new TimelineView { DataContext = timeline },
                Width = 472,
                Height = 200,
            };
            window.Show();
            AvaloniaTestHost.Pump();

            var button = window
                .GetVisualDescendants()
                .OfType<Button>()
                .Single(found => AutomationProperties.GetName(found) == "walk");
            Assert.Equal(272, button.TranslatePoint(default, window)!.Value.X, 1.0);
            Assert.Equal(100, button.Bounds.Width, 1.0);

            timeline.SeekShare(0.25);
            Assert.Equal(25, sought);
            window.Close();
            return Task.CompletedTask;
        });
}
