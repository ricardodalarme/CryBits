using System.Text.Json.Nodes;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Reading;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>A map may name a condition the game added, from its file to the bundle a server reads.</summary>
public sealed class GameConditionOnMapTests
{
    [Fact]
    public void A_warp_with_a_game_condition_compiles_and_reads_back()
    {
        var sample = Sample();
        var project = Directory.CreateTempSubdirectory("crybits-map-condition-").FullName;
        try
        {
            foreach (var file in Directory.EnumerateFiles(sample, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(project, Path.GetRelativePath(sample, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }

            var mapFile = Path.Combine(project, "maps", "wilds.json");
            var map = JsonNode.Parse(File.ReadAllText(mapFile))!;
            map["warps"]![0]!["conditions"] = new JsonArray(new JsonObject { ["type"] = "mygame.rested" });
            File.WriteAllText(mapFile, map.ToJsonString());

            var vocabulary = ContentVocabulary.BuiltIn.Register("mygame.rested", typeof(Rested));
            var output = Path.Combine(project, "content.cbz");
            var result = ContentCompiler.Compile(
                new ContentCompileRequest(
                    project,
                    Path.Combine(project, "assets"),
                    ContentRevision.New(),
                    ContentSchemaVersion.Current,
                    Strict: true,
                    output,
                    vocabulary
                )
            );
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Message)));

            var read = ContentBundleSnapshotReader.Read(
                File.ReadAllBytes(output),
                ContentSchemaIdentity.Compute(ContentSchemaVersion.Current),
                effects: vocabulary
            );

            Assert.NotNull(read.Snapshot);
            Assert.Contains(read.Snapshot.Maps.Items.SelectMany(static found => found.Definition.Warps), static warp =>
                warp.Conditions.Any(static condition => condition is Rested)
            );
        }
        finally
        {
            Directory.Delete(project, recursive: true);
        }
    }

    private static string Sample()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, "samples", "StarterGame");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("samples/StarterGame was not found above the test output.");
    }

    private sealed record Rested : Condition
    {
        public override string Type => "mygame.rested";

        public override string Describe() => "Rested";
    }
}
