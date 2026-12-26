using CryBits.Content.Bundles;
using CryBits.Core.Hashing;
using System.Globalization;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>Compiling the same project gives the same bytes.</summary>
public sealed class CompilerDeterminismTests
{
    /// <summary>Another folder, another moment and another culture give the same bundle.</summary>
    [Fact]
    public void Compile_gives_the_same_bytes_from_another_workspace_and_culture()
    {
        using var first = CompilerTestWorkspace.Create();
        using var second = CompilerTestWorkspace.Create();

        var (firstBytes, firstResult) = first.CompileToBytes();
        CultureInfo original = CultureInfo.CurrentCulture;
        byte[] secondBytes;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            secondBytes = second.CompileToBytes().Bytes;
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }

        Assert.NotEqual(first.Root, second.Root);
        Assert.Equal(firstBytes, secondBytes);
        Assert.Equal(ContentHash.From(firstBytes), firstResult.BundleHash);
        EmitForComparison(firstResult.BundleHash.ToHex());
    }

    /// <summary>The compiled artifact reads back with every section intact.</summary>
    [Fact]
    public void Compiled_bundle_reads_back()
    {
        using var workspace = CompilerTestWorkspace.Create();

        var read = ContentBundleReader.Read(
            workspace.CompileToBytes().Bytes,
            CryBits.Content.Catalogs.ContentSchemaIdentity.Compute(
                CryBits.Content.Catalogs.ContentSchemaVersion.Current));

        Assert.True(read.Success, read.Error?.Message);
        Assert.Equal(CompilerTestWorkspace.Revision, read.Bundle!.Revision);
        Assert.Equal(7, read.Bundle.Sections.Length);
    }

    // CI compares this file between operating systems.
    private static void EmitForComparison(string hash)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "CryBits.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        string folder = Path.Combine(directory.FullName, "artifacts", "determinism");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "bundle.txt"), hash + "\n");
    }
}
