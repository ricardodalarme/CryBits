using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Headless;
using Avalonia.Logging;
using CryBits.Client.UI;
using CryBits.Client.UI.Composition;
using CryBits.Client.UI.Design;
using CryBits.Client.UI.Views;
using CryBits.Client.UI.ViewModels;
using CryBits.Client.UI.Views.Controls;
using CryBits.UI.Hud;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CryBits.Client.UI.Tests;

/// <summary>
/// The shell composition and the binding contract the XAML must keep.
/// </summary>
public sealed class ShellBindingTests
{
    [Fact]
    public Task Composition_ResolvesTheShellAndTheSharedFocusCoordinator() => AvaloniaTestHost.Run(() =>
    {
        using ServiceProvider services = ClientUiComposition.Build();
        var window = services.GetRequiredService<ShellWindow>();
        var shell = Assert.IsType<ViewModels.ShellViewModel>(window.DataContext);
        Assert.IsType<ViewModels.LoginViewModel>(shell.Current);

        IUiFocusCoordinator coordinator = services.GetRequiredService<IUiFocusCoordinator>();
        Assert.Same(coordinator, services.GetRequiredService<CryBits.Client.Runtime.Input.IInputFocusSource>());
        Assert.NotNull(services.GetRequiredService<CryBits.Client.Runtime.Input.InputRouter>());
        Assert.IsType<PlaceholderGameViewportHost>(services.GetRequiredService<IGameViewportHost>());

        HudBinder binder = services.GetRequiredService<HudBinder>();
        HudFrame frame = binder.Bind(new HudViewport(1280, 720), HudViewState.Empty);
        Assert.Equal("Inventory", frame.Get(HudElementIds.InventoryButton).Text);
        Assert.Equal("Level", frame.Get(HudElementIds.PlayerLevelCaption).Text);
    });

    [Fact]
    public Task ShellWindow_RendersTheCurrentScreen() => AvaloniaTestHost.Run(() =>
    {
        using ServiceProvider services = ClientUiComposition.Build();
        var window = services.GetRequiredService<ShellWindow>();
        window.Show();
        Dispatcher.UIThread.RunJobs();

        ContentControl? host = FindContentControl(window);
        Assert.NotNull(host);
        host!.UpdateLayout();
        Assert.IsType<LoginView>(host.Presenter?.Child);

        window.Close();
        Dispatcher.UIThread.RunJobs();
    });

    [Fact]
    public Task Screens_ProduceNoBindingWarnings() => AvaloniaTestHost.Run(() =>
    {
        // Flush any queued render or layout work from a previous test before the sink is installed, so a
        // late pass from another screen cannot be attributed to the screens under test.
        AvaloniaTestHost.Pump();

        ILogSink? previous = Logger.Sink;
        var collector = new BindingLogCollector();
        Logger.Sink = collector;

        try
        {
            Render(new LoginView { DataContext = DesignData.Login });
            Render(new CharacterSelectView { DataContext = DesignData.CharacterSelect });
            Render(new GameView { DataContext = DesignData.Game });
            Render(new InventoryOverlayView { DataContext = DesignData.Inventory });
            Render(new ShopOverlayView { DataContext = DesignData.Shop });
            Render(new PartyOverlayView { DataContext = DesignData.Party });
            Render(new TradeOverlayView { DataContext = DesignData.Trade });
            Render(new SettingsOverlayView { DataContext = DesignData.Settings });
        }
        finally
        {
            Logger.Sink = previous;
        }

        Assert.True(
            collector.BindingMessages.Count == 0,
            string.Join(Environment.NewLine, collector.BindingMessages));
    });

    [Fact]
    public void EveryViewDeclaresACompiledBindingDataType()
    {
        string root = FindRepositoryRoot();
        string project = Path.Combine(root, "src", "CryBits.Client.UI", "CryBits.Client.UI.csproj");
        Assert.Contains("AvaloniaUseCompiledBindingsByDefault", File.ReadAllText(project), StringComparison.Ordinal);

        string[] views = Directory.GetFiles(
            Path.Combine(root, "src", "CryBits.Client.UI", "Views"),
            "*.axaml",
            SearchOption.AllDirectories);

        Assert.NotEmpty(views);

        foreach (string view in views)
        {
            string text = File.ReadAllText(view);
            Assert.True(
                text.Contains("x:DataType", StringComparison.Ordinal),
                FormattableString.Invariant($"{Path.GetFileName(view)} does not declare x:DataType."));
            Assert.DoesNotContain("ReflectionBinding", text, StringComparison.Ordinal);
        }
    }

    private static void Render(Control content)
    {
        var window = new Window { Width = 1280, Height = 720, Content = content };
        window.Show();
        AvaloniaTestHost.Pump();
        window.Close();
        AvaloniaTestHost.Pump();
    }

    private static ContentControl? FindContentControl(Control root)
    {
        foreach (Avalonia.Visual visual in root.GetVisualDescendants())
        {
            if (visual is ContentControl control)
            {
                return control;
            }
        }

        return null;
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "CryBits.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate the repository root.");
    }

    /// <summary>Collects binding-area warnings and errors.</summary>
    private sealed class BindingLogCollector : ILogSink
    {
        /// <summary>The collected messages.</summary>
        public List<string> BindingMessages { get; } = [];

        /// <inheritdoc />
        public bool IsEnabled(LogEventLevel level, string area) =>
            level >= LogEventLevel.Warning
            && (area.Contains("Binding", StringComparison.OrdinalIgnoreCase)
                || area.Contains("Data", StringComparison.OrdinalIgnoreCase));

        /// <inheritdoc />
        public void Log(LogEventLevel level, string area, object? source, string messageTemplate) =>
            Record(level, area, messageTemplate, []);

        /// <inheritdoc />
        public void Log(
            LogEventLevel level,
            string area,
            object? source,
            string messageTemplate,
            params object?[] propertyValues) =>
            Record(level, area, messageTemplate, propertyValues);

        private void Record(
            LogEventLevel level,
            string area,
            string template,
            object?[] values)
        {
            if (IsEnabled(level, area))
            {
                BindingMessages.Add(FormattableString.Invariant($"{level} {area}: {template} [{string.Join(", ", values)}]"));
            }
        }
    }
}
