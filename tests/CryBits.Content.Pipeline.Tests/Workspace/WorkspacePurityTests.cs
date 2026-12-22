using CryBits.Content.Tests;
namespace CryBits.Content.Pipeline.Tests.Workspace;

/// <summary>Verifies the workspace source and assembly stay free of IO, HTTP, and database types.</summary>
public sealed class WorkspacePurityTests
{
    /// <summary>The workspace sources contain no file, network, or database access.</summary>
    [Fact]
    public void Sources_do_not_reference_io_http_or_database_apis()
    {
        var root = FindRepositoryRoot();
        Assert.NotNull(root);

        var directory = Path.Combine(root, "src", "CryBits.Content.Pipeline", "Workspace");
        Assert.True(Directory.Exists(directory));

        var files = Directory.GetFiles(directory, "*.cs", SearchOption.AllDirectories);
        Assert.NotEmpty(files);

        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("System.IO", text, StringComparison.Ordinal);
            Assert.DoesNotContain("System.Net", text, StringComparison.Ordinal);
            Assert.DoesNotContain("HttpClient", text, StringComparison.Ordinal);
            Assert.DoesNotContain("DbContext", text, StringComparison.Ordinal);
            Assert.DoesNotContain("System.Data", text, StringComparison.Ordinal);
            Assert.DoesNotContain("CryBits.Persistence", text, StringComparison.Ordinal);
        }
    }

    private static string? FindRepositoryRoot()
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

        return null;
    }
}
