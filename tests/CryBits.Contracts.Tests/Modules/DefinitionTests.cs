using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Contracts.Modules;
using CryBits.Core.Ids;
using Mining.Shared;

namespace CryBits.Contracts.Tests.Modules;

public sealed class DefinitionTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("crybits-modules");

    public void Dispose() => _folder.Delete(recursive: true);

    private void Write(string file, string json)
    {
        var ores = _folder.CreateSubdirectory("definitions/mygame.ore");
        File.WriteAllText(Path.Combine(ores.FullName, file), json);
    }

    private static GameModel Model() => new GameBuilder().Add<MiningShared>().Build();

    [Fact]
    public void Module_definitions_are_read_by_type()
    {
        Write(
            "tin.json", /*lang=json,strict*/
            """{ "id": "0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5d", "name": "ore.tin", "experience": 3 }"""
        );

        var set = Model().LoadDefinitions(_folder.FullName, DefinitionSet.Empty);

        Assert.Equal(3, Assert.Single(set.Get<OreDefinition>().Items).Experience);
        Assert.Same(set.Items, set.Get<ItemDefinition>());
        Assert.Empty(DefinitionSet.Empty.Get<OreDefinition>().Items);
    }

    [Definition("mygame.recipe")]
    public sealed record RecipeDefinition : Definition<RecipeDefinition>
    {
        public ImmutableArray<Step> Steps { get; init; }

        public Dictionary<ContentId<ItemDefinition>, int> Costs { get; init; } = [];
    }

    public sealed record Step(ContentId<ItemDefinition> Item);

    [Fact]
    public void References_inside_records_and_dictionaries_are_checked()
    {
        var recipes = _folder.CreateSubdirectory("definitions/mygame.recipe");
        File.WriteAllText(
            Path.Combine(recipes.FullName, "r.json"),
            /*lang=json,strict*/
            """
            {
              "id": "0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a60", "name": "recipe.r",
              "steps": [ { "item": "0198f2d4-6c1a-7b3e-9d20-000000000001" } ],
              "costs": { "0198f2d4-6c1a-7b3e-9d20-000000000002": 3 }
            }
            """
        );

        var error = Assert.Throws<ModuleException>(() =>
            new GameBuilder()
                .AddDefinition<RecipeDefinition>()
                .Build()
                .LoadDefinitions(_folder.FullName, DefinitionSet.Empty)
        );

        Assert.Contains("field 'steps[0].item' refers to ItemDefinition", error.Message, StringComparison.Ordinal);
        Assert.Contains("field 'costs[0] (key)' refers to ItemDefinition", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_wrong_file_is_named_with_its_field()
    {
        Write(
            "a.json", /*lang=json,strict*/
            """{ "id": "0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5d", "name": "ore.a", "experience": 0 }"""
        );
        Write(
            "b.json",
            /*lang=json,strict*/
            """{ "id": "0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5e", "name": "ore.b", "experience": 1, "drop": "0198f2d4-6c1a-7b3e-9d20-000000000001" }"""
        );
        Write(
            "c.json", /*lang=json,strict*/
            """{ "id": "0198f2d4-6c1a-7b3e-9d20-5a1c2e3f4a5f", "name": "ore.c", "experiense": 1 }"""
        );

        var error = Assert.Throws<ModuleException>(() =>
            Model().LoadDefinitions(_folder.FullName, DefinitionSet.Empty)
        );

        Assert.Contains("a.json: field 'experience' must be above zero", error.Message, StringComparison.Ordinal);
        Assert.Contains("b.json: field 'drop' refers to ItemDefinition", error.Message, StringComparison.Ordinal);
        Assert.Contains("c.json", error.Message, StringComparison.Ordinal);
        Assert.Contains("experiense", error.Message, StringComparison.Ordinal);
    }
}
