using System.Text.Json.Nodes;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline.Diagnostics;
using CryBits.Content.Pipeline.Tests.Compiler;
using CryBits.Content.Reading;
using CryBits.Content.Validation;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using Xunit;

namespace CryBits.Content.Pipeline.Tests.Compiler;

/// <summary>Compiles authored item effects and verifies round-trip and field-level diagnostics.</summary>
public sealed class EffectCompilationTests
{
    /// <summary>Effects authored as JSON compile and decode back to the same typed records.</summary>
    [Fact]
    public void Item_effects_compile_and_round_trip()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
        {
            var definitions = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.DefinitionsPath])!.AsObject();
            definitions["items"]![0]!.AsObject()["effects"] = JsonNode.Parse(
                $$"""
                [
                  { "type": "heal", "amount": 42 },
                  { "type": "change_vital", "vital": "mp", "amount": -3 },
                  { "type": "give_item", "item": "{{CompilerTestWorkspace.ItemId}}", "amount": 2 },
                  { "type": "give_experience", "amount": 7 }
                ]
                """);
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = definitions.ToJsonString();
        });

        var (bytes, result) = workspace.CompileToBytes();
        var decoded = ContentBundleSnapshotReader.Read(bytes, result.SchemaHash);

        Assert.True(decoded.Success, decoded.Error?.Message);
        var item = Assert.Single(decoded.Snapshot!.Definitions.Items.Items);
        Assert.Equal(
            [
                new HealEffect(42),
                new ChangeVitalEffect(VitalKind.Mp, -3),
                new GiveItemEffect(new ContentId<ItemDefinition>(CompilerTestWorkspace.ItemId), 2),
                new GiveExperienceEffect(7),
            ],
            item.Effects);
    }

    /// <summary>An unregistered effect type fails with the file, item, effect path, and known names.</summary>
    [Fact]
    public void Unknown_effect_type_names_file_and_field()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
        {
            var definitions = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.DefinitionsPath])!.AsObject();
            definitions["items"]![0]!.AsObject()["effects"] = JsonNode.Parse(
                """[ { "type": "mygame.unknown", "amount": 3 } ]""");
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = definitions.ToJsonString();
        });

        var result = workspace.Compile();

        Assert.False(result.Success);
        var diagnostic = Assert.Single(
            result.Diagnostics,
            static candidate => candidate.Code == CompileDiagnosticCodes.UnknownEffectType);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains("definitions/core.json", diagnostic.Source, StringComparison.Ordinal);
        Assert.Contains("items[0]", diagnostic.Source, StringComparison.Ordinal);
        Assert.Contains("effects[0]", diagnostic.Source, StringComparison.Ordinal);
        Assert.Contains("mygame.unknown", diagnostic.Message, StringComparison.Ordinal);
    }

    /// <summary>The removed potion-effects field is rejected with a clear migration diagnostic.</summary>
    [Fact]
    public void Legacy_potion_effects_field_is_rejected()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
        {
            var definitions = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.DefinitionsPath])!.AsObject();
            var item = definitions["items"]![0]!.AsObject();
            item.Remove("effects");
            item["potionEffects"] = JsonNode.Parse("""[ { "vital": "hp", "amount": 20 } ]""");
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = definitions.ToJsonString();
        });

        var result = workspace.Compile();

        Assert.False(result.Success);
        var diagnostic = Assert.Single(
            result.Diagnostics,
            static candidate => candidate.Code == CompileDiagnosticCodes.LegacyPotionEffects);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains("potionEffects", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("effects", diagnostic.Message, StringComparison.Ordinal);
    }

    /// <summary>A missing effect amount names the item, effect index, and field.</summary>
    [Fact]
    public void Missing_effect_field_names_file_and_field()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
        {
            var definitions = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.DefinitionsPath])!.AsObject();
            definitions["items"]![0]!.AsObject()["effects"] = JsonNode.Parse(
                """[ { "type": "heal" } ]""");
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = definitions.ToJsonString();
        });

        var result = workspace.Compile();

        Assert.False(result.Success);
        var diagnostic = Assert.Single(
            result.Diagnostics,
            static candidate => candidate.Code == CompileDiagnosticCodes.InvalidValue
                && candidate.Message.Contains("amount", StringComparison.Ordinal));
        Assert.Contains("definitions/core.json", diagnostic.Source, StringComparison.Ordinal);
        Assert.Contains("items[0]", diagnostic.Source, StringComparison.Ordinal);
        Assert.Contains("effects[0]", diagnostic.Source, StringComparison.Ordinal);
    }

    /// <summary>A non-positive authored effect amount is caught by snapshot validation with its field path.</summary>
    [Fact]
    public void Invalid_effect_value_names_item_and_effect_field()
    {
        using var workspace = CompilerTestWorkspace.Create(static files =>
        {
            var definitions = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.DefinitionsPath])!.AsObject();
            definitions["items"]![0]!.AsObject()["effects"] = JsonNode.Parse(
                """[ { "type": "heal", "amount": -5 } ]""");
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = definitions.ToJsonString();
        });

        var result = workspace.Compile();

        Assert.False(result.Success);
        var source = FormattableString.Invariant($"item/{CompilerTestWorkspace.ItemId:D}");
        var diagnostic = Assert.Single(
            result.Diagnostics,
            candidate => candidate.Code == ValidationCodes.InvalidEffect && candidate.Source == source);
        Assert.Contains("effects[0].amount", diagnostic.Message, StringComparison.Ordinal);
    }

    /// <summary>A missing item reference in a give-item effect is reported with its field path.</summary>
    [Fact]
    public void Missing_effect_item_reference_names_effect_field()
    {
        var missing = Guid.Parse("22222222-0000-0000-0000-00000000ffff");
        using var workspace = CompilerTestWorkspace.Create(files =>
        {
            var definitions = JsonNode.Parse(files.Authoring[CompilerTestWorkspace.DefinitionsPath])!.AsObject();
            definitions["items"]![0]!.AsObject()["effects"] = JsonNode.Parse(
                $$"""[ { "type": "give_item", "item": "{{missing}}", "amount": 1 } ]""");
            files.Authoring[CompilerTestWorkspace.DefinitionsPath] = definitions.ToJsonString();
        });

        var result = workspace.Compile();

        Assert.False(result.Success);
        var source = FormattableString.Invariant($"item/{CompilerTestWorkspace.ItemId:D}");
        var diagnostic = Assert.Single(
            result.Diagnostics,
            candidate => candidate.Code == ValidationCodes.MissingItem && candidate.Source == source);
        Assert.Contains("effects[0].item", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains(missing.ToString("D"), diagnostic.Message, StringComparison.Ordinal);
    }
}
