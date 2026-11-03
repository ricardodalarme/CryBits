using CryBits.Client.Composition.Ticker;

namespace CryBits.Client.Host.Tests;

/// <summary>Verifies the host ticker enforces the UI thread contract.</summary>
public sealed class ClientFrameTickerTests
{
    [Fact]
    public void Ticker_refuses_to_start_off_the_ui_thread()
    {
        var dispatcher = new HostTestKit.RecordingUiDispatcher { IsCurrentThread = false };
        var ticker = new UiThreadGameFrameTicker(dispatcher);

        InvalidOperationException failure = Assert.Throws<InvalidOperationException>(
            () => ticker.Start(() => { }));

        Assert.Contains("UI thread", failure.Message, StringComparison.Ordinal);
        Assert.False(ticker.IsRunning);
    }

    [Fact]
    public void Ticker_invokes_the_callback_on_the_ui_thread()
    {
        var dispatcher = new HostTestKit.RecordingUiDispatcher { IsCurrentThread = true };
        var ticker = new UiThreadGameFrameTicker(dispatcher);
        var frames = 0;

        ticker.Start(() => frames++);
        ticker.Tick();
        ticker.Tick();

        Assert.True(ticker.IsRunning);
        Assert.Equal(2, frames);
        Assert.Equal(2, ticker.Frames);

        ticker.Stop();
        Assert.False(ticker.IsRunning);
    }

    [Fact]
    public void Background_tick_is_rejected()
    {
        var dispatcher = new HostTestKit.RecordingUiDispatcher { IsCurrentThread = true };
        var ticker = new UiThreadGameFrameTicker(dispatcher);
        ticker.Start(() => { });

        dispatcher.IsCurrentThread = false;

        Assert.Throws<InvalidOperationException>(() => ticker.Tick());
    }
}
