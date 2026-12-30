using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace CryBits.Editor.Tests;

/// <summary>
/// One shared headless Avalonia session for the test assembly.
/// </summary>
/// <remarks>
/// Avalonia has one UI thread per application, so every test dispatches onto the same session. The session
/// lives for the test process; disposing it between tests would tear down the dispatcher the next test
/// needs.
/// </remarks>
internal static class AvaloniaTestHost
{
    private static readonly Lazy<HeadlessUnitTestSession> LazySession = new(
        static () => HeadlessUnitTestSession.StartNew(typeof(TestAppBuilder)),
        LazyThreadSafetyMode.ExecutionAndPublication
    );

    /// <summary>Runs one action on the Avalonia UI thread.</summary>
    /// <param name="action">The action to run.</param>
    /// <returns>The action's task.</returns>
    public static Task Run(Action action) => LazySession.Value.Dispatch(action, CancellationToken.None);

    /// <summary>Runs one function on the Avalonia UI thread.</summary>
    /// <typeparam name="T">The result type.</typeparam>
    /// <param name="function">The function to run.</param>
    /// <returns>The function's result.</returns>
    public static Task<T> Run<T>(Func<T> function) => LazySession.Value.Dispatch(function, CancellationToken.None);

    /// <summary>Pumps pending dispatcher jobs and render ticks.</summary>
    public static void Pump()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Saves a picture of the window when <c>CRYBITS_SCREENSHOTS</c> names a folder.</summary>
    public static void Screenshot(TopLevel window, string name)
    {
        if (Environment.GetEnvironmentVariable("CRYBITS_SCREENSHOTS") is not { Length: > 0 } folder)
        {
            return;
        }

        Pump();
        window.CaptureRenderedFrame()?.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
    }

    /// <summary>Runs one asynchronous operation on the Avalonia UI thread.</summary>
    /// <param name="action">The operation to run.</param>
    /// <returns>The operation's task.</returns>
    /// <remarks>
    /// The session pumps the dispatcher until the operation completes, so work that resumes from a
    /// background thread is not left waiting.
    /// </remarks>
    public static Task RunAsync(Func<Task> action) =>
        LazySession.Value.Dispatch(
            async () =>
            {
                await action();
                return true;
            },
            CancellationToken.None
        );
}
