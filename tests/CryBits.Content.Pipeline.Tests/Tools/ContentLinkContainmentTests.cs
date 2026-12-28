using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Tools;

namespace CryBits.Content.Pipeline.Tests.Tools;

/// <summary>Symbolic links never take a project read, write or delete outside its folder.</summary>
public sealed class ContentLinkContainmentTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("crybits-links-").FullName;
    private readonly string _game;
    private readonly string _outside;

    public ContentLinkContainmentTests()
    {
        _game = Path.Combine(_root, "game");
        _outside = Directory.CreateDirectory(Path.Combine(_root, "outside")).FullName;
        ContentProject.Create(_game, ContentProjectTemplate.Starter);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Parent_segments_apply_after_the_link_before_them()
    {
        var modules = Directory.CreateDirectory(Path.Combine(_game, "modules")).FullName;
        Directory.CreateDirectory(Path.Combine(_outside, "dir"));
        File.WriteAllText(Path.Combine(_outside, "evil.dll"), "outside");
        Directory.CreateSymbolicLink(Path.Combine(modules, "sub"), "../../outside/dir");
        File.CreateSymbolicLink(Path.Combine(modules, "x.dll"), "sub/../evil.dll");

        var refused = Assert.Throws<ContentToolException>(() =>
            ContentPaths.ResolveInsideProject(_game, "modules/x.dll")
        );

        Assert.Equal("content.path.outside-project", refused.Code);
    }

    [Fact]
    public void A_link_loop_is_refused()
    {
        File.CreateSymbolicLink(Path.Combine(_game, "a"), "b");
        File.CreateSymbolicLink(Path.Combine(_game, "b"), "a");

        var refused = Assert.Throws<ContentToolException>(() => ContentPaths.ResolveInsideProject(_game, "a"));

        Assert.Equal("content.path.resolve-failed", refused.Code);
    }

    [Fact]
    public void A_link_at_the_temporary_name_is_not_written_through()
    {
        var project = ContentProject.Open(_game);
        var victim = Path.Combine(_outside, "victim.txt");
        File.WriteAllText(victim, "precious");
        File.CreateSymbolicLink(Path.Combine(_game, "localization", "en.json.tmp"), victim);

        var saved = project.SetLocalization("en", "links.key", "hello");

        Assert.True(saved.Saved);
        Assert.Equal("precious", File.ReadAllText(victim));
        Assert.Contains(
            "links.key",
            File.ReadAllText(Path.Combine(_game, "localization", "en.json")),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void A_folder_linked_outside_after_opening_is_not_written()
    {
        var project = ContentProject.Open(_game);
        var moved = Path.Combine(_outside, "localization");
        Directory.Move(Path.Combine(_game, "localization"), moved);
        Directory.CreateSymbolicLink(Path.Combine(_game, "localization"), moved);
        var file = Path.Combine(moved, "en.json");
        var before = File.ReadAllText(file);

        Assert.Throws<ContentToolException>(() => project.SetLocalization("en", "links.key", "hello"));

        Assert.Equal(before, File.ReadAllText(file));
        Assert.Single(Directory.GetFileSystemEntries(moved));
    }

    [Theory]
    [InlineData("localization")]
    [InlineData("rules.json")]
    [InlineData("assets")]
    public void A_project_with_a_link_leading_outside_does_not_open(string entry)
    {
        var path = Path.Combine(_game, entry);
        var moved = Path.Combine(_outside, entry);
        if (Directory.Exists(path))
        {
            Directory.Move(path, moved);
            Directory.CreateSymbolicLink(path, moved);
        }
        else
        {
            File.Move(path, moved);
            File.CreateSymbolicLink(path, moved);
        }

        var refused = Assert.Throws<ProjectFolderException>(() => ContentProject.Open(_game));

        Assert.Contains("symbolic link", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_link_that_stays_inside_the_project_still_works()
    {
        var path = Path.Combine(_game, "localization");
        Directory.Move(path, Path.Combine(_game, "text"));
        Directory.CreateSymbolicLink(path, "text");

        var saved = ContentProject.Open(_game).SetLocalization("en", "links.key", "hello");

        Assert.True(saved.Saved);
    }
}
