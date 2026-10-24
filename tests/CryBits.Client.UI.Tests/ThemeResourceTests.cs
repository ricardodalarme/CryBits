using Avalonia;
using Avalonia.Media;
using CryBits.Client.UI.Theme;
using CryBits.UI.Theme;
using System.Text.RegularExpressions;
using Xunit;

namespace CryBits.Client.UI.Tests;

/// <summary>
/// The theme projection and the dynamic-resource keys the XAML views bind through.
/// </summary>
public sealed class ThemeResourceTests
{
    private static readonly Regex DynamicResourcePattern = new(
        @"\{DynamicResource\s+([A-Za-z0-9._-]+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    [Fact]
    public Task EveryDynamicResourceKey_IsDefined() => AvaloniaTestHost.Run(() =>
    {
        Application application = Application.Current!;
        string root = FindRepositoryRoot();
        string views = Path.Combine(root, "src", "CryBits.Client.UI");
        string[] files = Directory.GetFiles(views, "*.axaml", SearchOption.AllDirectories);

        Assert.NotEmpty(files);

        var keys = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string file in files)
        {
            foreach (Match match in DynamicResourcePattern.Matches(File.ReadAllText(file)))
            {
                keys.Add(match.Groups[1].Value);
            }
        }

        Assert.NotEmpty(keys);
        var missing = keys
            .Where(key => !application.TryGetResource(key, null, out _))
            .ToList();

        Assert.True(
            missing.Count == 0,
            "Missing theme resources: " + string.Join(", ", missing));
    });

    [Fact]
    public Task SpacingKeys_StripTheThemeNamespaceAndCarryThePixelValue() => AvaloniaTestHost.Run(() =>
    {
        Assert.Equal("ui.space.md", UiThemeResourceKeys.Space(UiThemeTokenNames.SpaceMd));
        Assert.Equal("ui.inset.md", UiThemeResourceKeys.Inset(UiThemeTokenNames.SpaceMd));
        Assert.Equal("ui.space.xs", UiThemeResourceKeys.Space(UiThemeTokenNames.SpaceXs));

        Application application = Application.Current!;
        Assert.True(application.TryGetResource("ui.space.md", null, out object? space));
        Assert.Equal(12.0, Assert.IsType<double>(space));

        Assert.True(application.TryGetResource("ui.inset.md", null, out object? inset));
        Assert.Equal(new Thickness(12), Assert.IsType<Thickness>(inset));

        Assert.True(application.TryGetResource("ui.space.none", null, out object? none));
        Assert.Equal(0.0, Assert.IsType<double>(none));
    });

    [Fact]
    public void ThemeTokens_RemainNamespacedForDataConsumers()
    {
        // The projection strips only the resource-key prefix; the theme data keeps the namespaced token so a
        // document and a color/radius token cannot collide.
        Assert.Equal("spacing.md", UiThemeTokenNames.SpaceMd);
        Assert.Equal("radius.md", UiThemeTokenNames.RadiusMd);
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
}
