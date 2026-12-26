using CryBits.Content.Definitions;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Tools;
using CryBits.Content.Pipeline.Workspace.Documents;
using System.Text.Json.Nodes;
using Xunit;

namespace CryBits.Content.Pipeline.Tests.Workspace;

/// <summary>Conditions, effects and formulas are checked wherever a maker writes them.</summary>
public sealed class ContentRuleValidationTests : IDisposable
{
    private const string Missing = "99999999-9999-4999-8999-999999999999";
    private const string Unpicked = "00000000-0000-0000-0000-000000000000";

    private readonly string _root = Directory.CreateTempSubdirectory("crybits-rules-").FullName;

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData("""{"type":"has_item","item":"ID"}""")]
    [InlineData("""{"type":"item_equipped","item":"ID"}""")]
    [InlineData("""{"type":"class","classId":"ID"}""")]
    [InlineData("""{"type":"quest_state","quest":"ID","state":"Active"}""")]
    [InlineData("""{"type":"map","map":"ID"}""")]
    public void An_unpicked_or_missing_reference_in_a_condition_is_an_error_and_the_project_still_opens(string condition)
    {
        foreach (var id in new[] { Unpicked, Missing })
        {
            var folder = Path.Combine(_root, Guid.NewGuid().ToString("N"));
            var project = ContentProject.Create(folder, ContentProjectTemplate.Starter);

            var change = project.AddDefinition(ContentType.Of<ItemDefinition>(), Item(
                useConditions: new JsonArray(JsonNode.Parse(condition.Replace("ID", id, StringComparison.Ordinal))),
                effects: new JsonArray()));

            Assert.False(change.Result.IsValid);
            Assert.Contains(project.Validate(TestContext.Current.CancellationToken).Diagnostics, static d => d.Message.Contains("useConditions[0]", StringComparison.Ordinal));
            ContentProject.Open(folder);
        }
    }

    [Theory]
    [InlineData("""{"type":"give_item","item":"ID","amount":1}""")]
    [InlineData("""{"type":"take_item","item":"ID","amount":1}""")]
    [InlineData("""{"type":"warp","map":"ID","position":{"x":1,"y":1}}""")]
    public void A_dialogue_effect_with_an_unpicked_or_missing_reference_is_an_error(string effect)
    {
        foreach (var id in new[] { Unpicked, Missing })
        {
            var folder = Path.Combine(_root, Guid.NewGuid().ToString("N"));
            var project = ContentProject.Create(folder, ContentProjectTemplate.Starter);

            var change = project.AddDefinition(
                ContentType.Of<DialogueDefinition>(),
                Dialogue(new JsonArray(), new JsonArray(JsonNode.Parse(effect.Replace("ID", id, StringComparison.Ordinal)))));

            Assert.False(change.Result.IsValid);
            Assert.Contains(project.Validate(TestContext.Current.CancellationToken).Diagnostics, static d => d.Message.Contains("effects[0]", StringComparison.Ordinal));
            ContentProject.Open(folder);
        }
    }

    [Theory]
    [InlineData("""{"type":"stat","statKey":"strenght >","value":1}""")]
    [InlineData("""{"type":"stat","statKey":"strenght","value":1}""")]
    [InlineData("""{"type":"formula","expression":"strenght * 2"}""")]
    public void A_dialogue_condition_with_a_wrong_formula_is_an_error(string condition)
    {
        var project = ContentProject.Create(Path.Combine(_root, "formula"), ContentProjectTemplate.Starter);

        var change = project.AddDefinition(
            ContentType.Of<DialogueDefinition>(),
            Dialogue(new JsonArray(JsonNode.Parse(condition)), new JsonArray()));

        Assert.False(change.Result.IsValid);
    }

    [Fact]
    public void A_damage_formula_with_an_unknown_name_is_an_error_that_names_it()
    {
        var project = ContentProject.Create(Path.Combine(_root, "damage"), ContentProjectTemplate.Starter);

        var good = project.ChangeRules(new JsonObject
        {
            ["combat"] = new JsonObject { ["damageFormula"] = "base + strength - target.defense / 2" },
        });
        Assert.True(good.IsValid);

        var bad = project.ChangeRules(new JsonObject
        {
            ["combat"] = new JsonObject { ["damageFormula"] = "strenght * 2" },
        });
        Assert.False(bad.IsValid);
        Assert.Contains(project.Validate(TestContext.Current.CancellationToken).Diagnostics, static d => d.Message.Contains("'strenght'", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("base + var.bonus")]
    [InlineData("base + world.bonus")]
    [InlineData("base * party.size")]
    public void A_damage_formula_can_read_variables_and_party_size(string formula)
    {
        var project = ContentProject.Create(Path.Combine(_root, "damage-scope"), ContentProjectTemplate.Starter);

        var change = project.ChangeRules(new JsonObject
        {
            ["combat"] = new JsonObject { ["damageFormula"] = formula },
        });

        Assert.True(change.IsValid);
    }

    private static JsonObject Item(JsonArray useConditions, JsonArray effects) => new()
    {
        ["id"] = "92000000-0000-4000-8000-000000000001",
        ["name"] = "item.test.name",
        ["icon"] = "0b6f6c1e-5a43-4f0e-9d0b-2f5c1a7e4b01",
        ["kind"] = "consumable",
        ["stackable"] = true,
        ["maxStack"] = 5,
        ["price"] = 1,
        ["potionExperience"] = 0,
        ["modifiers"] = new JsonArray(),
        ["effects"] = effects,
        ["useConditions"] = useConditions,
    };

    private static JsonObject Dialogue(JsonArray conditions, JsonArray effects) => new()
    {
        ["id"] = "92000000-0000-4000-8000-000000000002",
        ["nodes"] = new JsonArray(new JsonObject
        {
            ["key"] = "start",
            ["text"] = "dialogue.test.text",
            ["choices"] = new JsonArray(new JsonObject
            {
                ["text"] = "dialogue.test.choice",
                ["conditions"] = conditions,
                ["effects"] = effects,
            }),
        }),
    };
}
