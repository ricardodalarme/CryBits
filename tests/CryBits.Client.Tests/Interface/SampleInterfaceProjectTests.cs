using System.Text.Json;
using Xunit;

namespace CryBits.Client.Tests.Interface;

/// <summary>The sample's interface project lists what its folder holds.</summary>
public sealed class SampleInterfaceProjectTests
{
    // Gum only shows a screen its project lists; an unlisted one closed the game when its button was pressed.
    [Theory]
    [InlineData("Screens", "*.gusj", "ScreenReferences")]
    [InlineData("Components", "*.gucj", "ComponentReferences")]
    public void Every_interface_file_is_listed_in_the_project(string folder, string pattern, string references)
    {
        string ui = Path.Combine(RepositoryRoot(), "samples", "StarterGame", "ui");
        using JsonDocument project = JsonDocument.Parse(File.ReadAllText(Path.Combine(ui, "Game.gumj")));
        string[] listed =
        [
            .. project.RootElement.GetProperty(references).EnumerateArray()
                .Select(static entry => entry.GetProperty("Name").GetString()!),
        ];
        string directory = Path.Combine(ui, folder);
        IEnumerable<string> files = Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, pattern, SearchOption.AllDirectories)
            : [];

        Assert.All(
            files.Select(file => Path.ChangeExtension(Path.GetRelativePath(directory, file), null).Replace('\\', '/')),
            name => Assert.Contains(name, listed));
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CryBits.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository root was not found.");
    }
}
