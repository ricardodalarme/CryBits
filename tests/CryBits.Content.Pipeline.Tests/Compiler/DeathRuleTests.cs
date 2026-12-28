using CryBits.Content.Catalogs;
using CryBits.Content.Reading;
using CryBits.Content.Rules;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>What a map says about dying survives authoring, compiling and reading the bundle.</summary>
public sealed class DeathRuleTests
{
    [Fact]
    public void The_maps_cost_and_return_place_reach_the_bundle()
    {
        var back = CompilerTestWorkspace.FirstMapId;
        using var workspace = CompilerTestWorkspace.Create(files =>
        {
            var path = CompilerTestWorkspace.FirstMapPath;
            var map = files.Authoring[path];
            files.Authoring[path] = map.Insert(
                map.IndexOf('{') + 1,
                $$"""
                "death": { "experiencePercent": 7, "respawn": { "map": "{{back:D}}", "position": { "x": 1, "y": 2 }, "facing": "left" } },
                """
            );
        });

        var (bytes, _) = workspace.CompileToBytes();

        var read = ContentBundleSnapshotReader.Read(bytes, ContentSchemaIdentity.Compute(ContentSchemaVersion.Current));
        Assert.True(read.Success, read.Error?.Message);
        Assert.True(read.Snapshot!.Maps.TryGet(new MapId(back), out var found));
        Assert.Equal(7, found.Definition.Death.ExperiencePercent);
        var respawn = Assert.NotNull(found.Definition.Death.Respawn);
        Assert.Equal(new TilePosition(1, 2), respawn.Position);
        Assert.Equal(Direction.Left, respawn.Facing);
        Assert.Equal(DeathRules.Default, read.Snapshot.Rules.Death);
    }
}
