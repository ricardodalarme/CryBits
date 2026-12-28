using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using CryBits.Editor.Composition;
using CryBits.Editor.Services;
using CryBits.Editor.ViewModels;
using CryBits.Editor.Views;
using Microsoft.Extensions.DependencyInjection;

namespace CryBits.Editor.Tests;

/// <summary>The recent-project picker opens the chosen folder, and only that folder.</summary>
public sealed class RecentProjectsPickerTests : IDisposable
{
    private readonly string _first = StarterGameCopy.Create();
    private readonly string _second = StarterGameCopy.Create();
    private readonly string _recent = Path.GetTempFileName();

    public void Dispose()
    {
        Directory.Delete(_first, recursive: true);
        Directory.Delete(_second, recursive: true);
        File.Delete(_recent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Choosing_a_recent_folder_opens_it_once(bool afterAnother) =>
        AvaloniaTestHost.RunAsync(async () =>
        {
            File.WriteAllLines(_recent, afterAnother ? [_first, _second] : [_second]);
            using var provider = EditorComposition.Build(new EditorShellOptions { RecentProjectsFile = _recent });
            var shell = provider.GetRequiredService<ShellViewModel>();
            var window = provider.GetRequiredService<ShellWindow>();
            window.Show();
            AvaloniaTestHost.Pump();
            var picker = window
                .GetLogicalDescendants()
                .OfType<ComboBox>()
                .Single(box => AutomationProperties.GetName(box) == "Recent projects");
            var opened = new List<string?>();
            shell.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(ShellViewModel.IsBusy) && shell.IsBusy)
                {
                    opened.Add(shell.ProjectPath);
                }
            };

            picker.SelectedIndex = afterAnother ? 1 : 0;

            // A loaded machine can take a while to open the project, so wait for that first.
            for (var i = 0; i < 3000 && (shell.ProjectPath is null || shell.IsBusy); i++)
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
                AvaloniaTestHost.Pump();
            }

            // Then keep watching: the fault was the same folder opening again and again.
            for (var i = 0; i < 100; i++)
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
                AvaloniaTestHost.Pump();
            }

            Assert.Single(opened);
            Assert.Equal(Path.GetFullPath(_second), shell.ProjectPath);
            window.Close();
        });
}
