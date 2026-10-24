using Avalonia.Controls;
using Avalonia.Headless;
using CryBits.Client.UI.Views.Controls;
using Xunit;

namespace CryBits.Client.UI.Tests;

/// <summary>
/// The Avalonia control's create/resize/present/destroy contract with <see cref="IGameViewportHost"/>.
/// </summary>
public sealed class GameViewportHostTests
{
    [Fact]
    public Task Control_CreatesResizesPresentsAndDestroysTheHost() => AvaloniaTestHost.Run(() =>
    {
        var host = new PlaceholderGameViewportHost();
        var control = new GameViewportHostControl { Host = host };
        var window = new Window { Width = 1024, Height = 768, Content = control };

        try
        {
            window.Show();
            AvaloniaTestHost.Pump();

            Assert.True(host.IsCreated);
            Assert.Equal(1, host.CreateCount);
            Assert.Equal(0, host.ResizeCount);
            Assert.True(host.Bounds.Width > 0);
            Assert.True(host.Bounds.Height > 0);
            Assert.True(host.Bounds.DpiScale > 0);
            Assert.True(host.RenderCount > 0);
            Assert.True(host.ReceivedDrawingContext);

            window.Width = 1280;
            window.Height = 720;
            AvaloniaTestHost.Pump();

            Assert.Equal(1, host.CreateCount);
            Assert.True(host.ResizeCount > 0);
            Assert.Equal(1280, host.Bounds.Width, 1);
            Assert.Equal(720, host.Bounds.Height, 1);

            window.Content = null;
            AvaloniaTestHost.Pump();

            Assert.False(host.IsCreated);
            Assert.Equal(1, host.DestroyCount);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public Task Control_SwappingTheHost_DestroysTheOutgoingOneAndCreatesTheIncomingOne() =>
        AvaloniaTestHost.Run(() =>
        {
            var first = new PlaceholderGameViewportHost();
            var second = new PlaceholderGameViewportHost();
            var control = new GameViewportHostControl { Host = first };
            var window = new Window { Width = 1024, Height = 768, Content = control };

            try
            {
                window.Show();
                AvaloniaTestHost.Pump();
                Assert.True(first.IsCreated);
                Assert.Equal(1, first.CreateCount);

                control.Host = second;
                AvaloniaTestHost.Pump();

                Assert.False(first.IsCreated);
                Assert.Equal(1, first.DestroyCount);
                Assert.True(second.IsCreated);
                Assert.Equal(1, second.CreateCount);
                Assert.Equal(0, second.DestroyCount);

                control.Host = null;
                AvaloniaTestHost.Pump();

                Assert.Equal(1, second.DestroyCount);
                Assert.False(second.IsCreated);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Control_FollowsDpiScaling_WhenTheWindowScales() => AvaloniaTestHost.Run(() =>
    {
        var host = new PlaceholderGameViewportHost();
        var control = new GameViewportHostControl { Host = host };
        var window = new Window { Width = 800, Height = 600, Content = control };

        try
        {
            window.Show();
            AvaloniaTestHost.Pump();

            double before = host.Bounds.DpiScale;
            window.SetRenderScaling(2.0);
            AvaloniaTestHost.Pump();

            Assert.True(host.ResizeCount > 0);
            Assert.NotEqual(before, host.Bounds.DpiScale);
            Assert.Equal(2.0, host.Bounds.DpiScale, 3);
        }
        finally
        {
            window.Close();
        }
    });
}
