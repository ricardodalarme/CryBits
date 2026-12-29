using CryBits.Content.Catalogs;
using CryBits.Content.Maps.Areas;
using CryBits.Content.Reading;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>Each value of a map's fight rule survives authoring, compiling and reading the bundle.</summary>
public sealed class MapFightRuleTests
{
    [Theory]
    [InlineData(null, MapFightRule.Game)]
    [InlineData("game", MapFightRule.Game)]
    [InlineData("safe", MapFightRule.Safe)]
    [InlineData("free", MapFightRule.Free)]
    public void The_authored_rule_reaches_the_bundle(string? authored, MapFightRule expected)
    {
        using var workspace = CompilerTestWorkspace.Create(files =>
        {
            if (authored is not null)
            {
                var path = CompilerTestWorkspace.FirstMapPath;
                var map = files.Authoring[path];
                files.Authoring[path] = map.Insert(map.IndexOf('{') + 1, $"\n  \"fightRule\": \"{authored}\",");
            }
        });

        var (bytes, _) = workspace.CompileToBytes();

        var read = ContentBundleSnapshotReader.Read(bytes, ContentSchemaIdentity.Compute(ContentSchemaVersion.Current));
        Assert.True(read.Success, read.Error?.Message);
        var id = new MapId(CompilerTestWorkspace.FirstMapId);
        Assert.True(read.Snapshot!.Maps.TryGet(id, out var map));
        Assert.Equal(expected, map.Definition.FightRule);
    }
}
