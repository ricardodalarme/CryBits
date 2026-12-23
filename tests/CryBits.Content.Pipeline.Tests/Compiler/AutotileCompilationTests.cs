using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline;
using CryBits.Content.Reading;
using CryBits.Content.Validation;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>Compiles and decodes tilesets that carry autotile rules.</summary>
public sealed class AutotileCompilationTests
{
    private static readonly string SixteenTiles = string.Join(",", Enumerable.Repeat(0, 16));
    private static readonly string Blob47Tiles = string.Join(",", Enumerable.Range(0, 47).Select(index => index % 2));

    /// <summary>A 16-tile autotile compiles, round-trips through the bundle, and keeps its rule.</summary>
    [Fact]
    public void Compile_round_trips_a_sixteen_tile_autotile()
    {
        using var workspace = CompilerTestWorkspace.Create(
            files => AddAutotile(files, "water", "sixteen", SixteenTiles));

        var (bytes, result) = workspace.CompileToBytes();

        var decoded = ContentBundleSnapshotReader.Read(bytes, result.SchemaHash);
        Assert.True(decoded.Success, decoded.Error?.Message);
        var tileset = decoded.Snapshot!.Definitions.Tilesets.Get(
            new CryBits.Core.Ids.ContentId<TilesetDefinition>(CompilerTestWorkspace.TilesetId));
        var autotile = Assert.Single(tileset.Autotiles);
        Assert.Equal("water", autotile.Name);
        Assert.Equal(AutotileLayout.Sixteen, autotile.Layout);
        Assert.Equal(16, autotile.Tiles.Length);
        Assert.All(autotile.Tiles, tile => Assert.Equal(0, tile));
    }

    /// <summary>A 47-tile blob autotile compiles and keeps its tile order.</summary>
    [Fact]
    public void Compile_round_trips_a_blob47_autotile()
    {
        using var workspace = CompilerTestWorkspace.Create(
            files => AddAutotile(files, "sea", "blob47", Blob47Tiles));

        var (bytes, result) = workspace.CompileToBytes();

        var decoded = ContentBundleSnapshotReader.Read(bytes, result.SchemaHash);
        Assert.True(decoded.Success, decoded.Error?.Message);
        var tileset = decoded.Snapshot!.Definitions.Tilesets.Get(
            new CryBits.Core.Ids.ContentId<TilesetDefinition>(CompilerTestWorkspace.TilesetId));
        var autotile = Assert.Single(tileset.Autotiles);
        Assert.Equal(AutotileLayout.Blob47, autotile.Layout);
        Assert.Equal(47, autotile.Tiles.Length);
        Assert.Equal(
            Enumerable.Range(0, 47).Select(index => index % 2),
            autotile.Tiles);
    }

    /// <summary>An autotile with the wrong number of tiles fails validation.</summary>
    [Fact]
    public void Compile_rejects_an_autotile_with_the_wrong_tile_count()
    {
        using var workspace = CompilerTestWorkspace.Create(
            files => AddAutotile(files, "broken", "blob47", "0,1,0"));

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(
            result.Diagnostics,
            diagnostic => diagnostic.Code == ValidationCodes.InvalidAutotile);
    }

    /// <summary>An autotile that references an unknown tile index fails validation.</summary>
    [Fact]
    public void Compile_rejects_an_autotile_that_references_an_unknown_tile()
    {
        using var workspace = CompilerTestWorkspace.Create(
            files => AddAutotile(files, "broken", "sixteen", string.Join(",", Enumerable.Repeat(9, 16))));

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(
            result.Diagnostics,
            diagnostic => diagnostic.Code == ValidationCodes.MissingAutotileTile);
    }

    /// <summary>An unknown layout name is an unknown-enum diagnostic.</summary>
    [Fact]
    public void Compile_rejects_an_unknown_autotile_layout()
    {
        using var workspace = CompilerTestWorkspace.Create(
            files => AddAutotile(files, "broken", "hex64", SixteenTiles));

        var result = workspace.Compile();

        Assert.False(result.Success);
        Assert.Contains(
            result.Diagnostics,
            diagnostic => diagnostic.Code == CryBits.Content.Pipeline.Diagnostics.CompileDiagnosticCodes.UnknownEnum);
    }

    private static void AddAutotile(WorkspaceFiles files, string name, string layout, string tiles)
    {
        var path = CompilerTestWorkspace.DefinitionsPath;
        files.Authoring[path] = files.Authoring[path].Replace(
            "\"tileHeight\": 32,",
            $"\"tileHeight\": 32,\n              \"autotiles\": [ {{ \"name\": \"{name}\", \"layout\": \"{layout}\", \"tiles\": [{tiles}] }} ],",
            StringComparison.Ordinal);
    }
}
