using CryBits.Content.Catalogs;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Reading;
using CryBits.Content.Validation;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>A map's copy rule survives authoring, compiling and reading the bundle, and is checked.</summary>
public sealed class MapCopyRuleTests
{
    [Theory]
    [InlineData(null, MapCopies.Shared, null)]
    [InlineData( /*lang=json,strict*/
        """{ "kind": "shared" }""",
        MapCopies.Shared,
        null
    )]
    [InlineData( /*lang=json,strict*/
        """{ "kind": "player", "resetSeconds": 0 }""",
        MapCopies.Player,
        0
    )]
    [InlineData( /*lang=json,strict*/
        """{ "kind": "party" }""",
        MapCopies.Party,
        null
    )]
    public void The_authored_rule_reaches_the_bundle(string? authored, MapCopies kind, int? seconds)
    {
        // The second map: no class starts there, so it may be copied.
        using var workspace = CompilerTestWorkspace.Create(files =>
            SetCopies(files, CompilerTestWorkspace.SecondMapPath, authored)
        );

        var (bytes, _) = workspace.CompileToBytes();

        var read = ContentBundleSnapshotReader.Read(bytes, ContentSchemaIdentity.Compute(ContentSchemaVersion.Current));
        Assert.True(read.Success, read.Error?.Message);
        Assert.True(read.Snapshot!.Maps.TryGet(new MapId(CompilerTestWorkspace.SecondMapId), out var map));
        Assert.Equal(new MapCopyRule(kind, seconds), map.Definition.Copy);
    }

    [Theory]
    [InlineData( /*lang=json,strict*/
        """{ "kind": "guild" }"""
    )]
    [InlineData( /*lang=json,strict*/
        """{ "kind": "party", "resetSeconds": -1 }"""
    )]
    public void A_rule_that_cannot_be_is_refused(string authored)
    {
        using var workspace = CompilerTestWorkspace.Create(files =>
            SetCopies(files, CompilerTestWorkspace.SecondMapPath, authored)
        );

        Assert.False(workspace.Compile().Success);
    }

    [Fact]
    public void A_class_cannot_start_on_a_copied_map()
    {
        using var workspace = CompilerTestWorkspace.Create(files =>
            SetCopies(
                files,
                CompilerTestWorkspace.FirstMapPath, /*lang=json,strict*/
                """{ "kind": "party" }"""
            )
        );

        var result = workspace.Compile();

        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == ValidationCodes.StartOnCopiedMap);
    }

    private static void SetCopies(WorkspaceFiles files, string path, string? authored)
    {
        if (authored is not null)
        {
            var map = files.Authoring[path];
            files.Authoring[path] = map.Insert(map.IndexOf('{') + 1, $"\n  \"copy\": {authored},");
        }
    }
}
