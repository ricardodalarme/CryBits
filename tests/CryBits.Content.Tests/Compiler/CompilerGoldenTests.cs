using CryBits.Content.Compiler;
using CryBits.Content.Format.Bundles;
using CryBits.Core.Hashing;

namespace CryBits.Content.Tests.Compiler;

/// <summary>Pins the whole compile pipeline to the checked-in golden bundle.</summary>
/// <remarks>
/// A failure means the artifact changed. The golden covers assets, definitions, maps, rules,
/// localization, UI documents, metadata, bundle layout, and hashing, so it is regenerated only with a
/// deliberate compiler format change.
/// </remarks>
public sealed class CompilerGoldenTests
{
    /// <summary>The fixture compiles to exactly the checked-in bytes and hash.</summary>
    [Fact]
    public void Compile_matches_the_golden_bundle()
    {
        using var workspace = CompilerTestWorkspace.Create();

        var (bytes, result) = workspace.CompileToBytes();

        Assert.Equal(GoldenData.Length, bytes.Length);
        Assert.Equal(GoldenData.Hash, result.BundleHash.ToHex());
        Assert.Equal(GoldenData.Bytes, bytes);
    }

    /// <summary>Two independent workspaces produce the same golden bytes.</summary>
    [Fact]
    public void Compile_matches_the_golden_from_a_fresh_workspace()
    {
        using var first = CompilerTestWorkspace.Create();
        using var second = CompilerTestWorkspace.Create();

        var firstBytes = first.CompileToBytes().Bytes;
        var secondBytes = second.CompileToBytes().Bytes;

        Assert.NotEqual(first.Root, second.Root);
        Assert.Equal(GoldenData.Bytes, firstBytes);
        Assert.Equal(GoldenData.Bytes, secondBytes);
    }

    /// <summary>The golden artifact reads back with every section intact.</summary>
    [Fact]
    public void Golden_bundle_reads_back()
    {
        var read = ContentBundleReader.Read(
            GoldenData.Bytes,
            ContentHash.FromUtf8(
                FormattableString.Invariant(
                    $"crybits.content.schema.{CryBits.Content.Catalogs.ContentSchemaVersion.Current.Value}")));

        Assert.True(read.Success, read.Error?.Message);
        Assert.Equal(CompilerTestWorkspace.Revision, read.Bundle!.Revision);
        Assert.Equal(7, read.Bundle.Sections.Length);
        Assert.Equal(ContentHash.From(GoldenData.Bytes), ContentHash.Parse(GoldenData.Hash));
    }
}
