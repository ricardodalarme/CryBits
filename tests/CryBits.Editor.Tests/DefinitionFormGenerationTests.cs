using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Spells;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;

namespace CryBits.Editor.Tests;

/// <summary>
/// A definition type a module adds gets a usable generated form without editor code, and the module can
/// replace one field or the whole form.
/// </summary>
public sealed class DefinitionFormGenerationTests
{
    [Fact]
    public void ModuleDefinition_GetsAUsableReflectedFormWithNoEditorCode()
    {
        var draft = EditorTestData.DefinitionBase();
        var registry = DefinitionFormRegistry.CreateDefault();
        var form = new DefinitionForm(typeof(TestOreDefinition), EditorTestData.Session(), registry);
        form.Sync(draft, null, sameId: true);
        form.StartNew();

        var names = form.Fields.Select(static field => field.Name).ToArray();
        Assert.Contains("Name", names);
        Assert.Contains("Description", names);
        Assert.Contains("Experience", names);
        Assert.Contains("RequiredLevel", names);
        Assert.Contains("Drop", names);

        var experience = form.Adapter!.GetProperties()["Experience"]!;
        Assert.Equal("Experience", experience.DisplayName);
        Assert.Equal(typeof(int), experience.PropertyType);

        var drop = form.Adapter.GetProperties()["Drop"]!;
        Assert.Equal(typeof(ReferenceChoice), drop.PropertyType);
        Assert.Contains(form.ChoicesOf("Drop"), choice => choice.Id == EditorTestData.ItemId.Value.ToString("D"));

        form.SetValue("Name", "Iron ore");
        form.SetValue("Experience", 30);
        form.SetValue("RequiredLevel", 2);
        form.SelectReference("Drop", EditorTestData.ItemId.Value);

        var ore = Assert.IsType<TestOreDefinition>(form.Record);
        Assert.Equal(30, ore.Experience);
        Assert.Equal(2, ore.RequiredLevel);
        Assert.Equal(EditorTestData.ItemId, ore.Drop);
        Assert.False(ore.Name.IsEmpty);
    }

    [Fact]
    public void RecordAnnotations_LabelTheFormAndAListOfReferencesIsPickedFrom()
    {
        var fields = DefinitionFormSchema.Auto(typeof(NpcDefinition)).Fields;

        var spells = fields.Single(static field => field.Name == "Spells");
        Assert.Equal("Behavior", spells.Category);
        var column = Assert.Single(spells.ListColumns);
        Assert.Equal(DefinitionFieldKind.Reference, column.Kind);
        Assert.Equal(typeof(SpellDefinition), column.ReferenceType);
        Assert.Equal("Physical power.", fields.Single(static field => field.Name == "Stats.Strength").Description);
        Assert.DoesNotContain(fields, static field => field.Name == "Resistances");
    }

    [Fact]
    public void ModuleCanReplaceOneFieldAndTheWholeForm()
    {
        var registry = DefinitionFormRegistry.CreateDefault();
        var replacement = new DefinitionFieldSpec
        {
            Name = "Experience",
            DisplayName = "Experience points",
            Category = "Mining",
            Description = "Experience granted for mining the ore.",
            ValueType = typeof(int),
            Kind = DefinitionFieldKind.Integer,
            Getter = static record => ((TestOreDefinition)record).Experience,
            Setter = static (record, value) => ((TestOreDefinition)record) with { Experience = (int)value! },
        };
        registry.ReplaceField<TestOreDefinition>("Experience", replacement);
        var schema = registry.SchemaFor<TestOreDefinition>();
        var field = schema.Fields.Single(static candidate => candidate.Name == "Experience");
        Assert.Equal("Experience points", field.DisplayName);
        Assert.Equal("Mining", field.Category);

        var whole = DefinitionFormSchema.Create(typeof(TestOreDefinition), [replacement]);
        registry.RegisterForm<TestOreDefinition>(whole);
        var replaced = registry.SchemaFor<TestOreDefinition>();
        Assert.Single(replaced.Fields);
        Assert.Equal("Experience points", replaced.Fields[0].DisplayName);
    }

    [Fact]
    public void CustomEffectsAndConditions_AppearInRecordAndClassForms()
    {
        var vocabulary = ContentVocabulary
            .BuiltIn.Register<TestSparkEffect>("test.spark")
            .Register<TestSunnyCondition>("test.sunny");
        var registry = DefinitionFormRegistry.CreateDefault(vocabulary);

        var itemEffects = registry
            .SchemaFor<ItemDefinition>()
            .Fields.Single(static f => f.Name == "Effects")
            .ListColumns.Single(static c => c.Name == "Kind");
        Assert.Contains(itemEffects.Options!, OptionName("test.spark"));

        var itemConditions = registry
            .SchemaFor<ItemDefinition>()
            .Fields.Single(static f => f.Name == "UseConditions")
            .ListColumns.Single(static c => c.Name == "Kind");
        Assert.Contains(itemConditions.Options!, OptionName("test.sunny"));

        var classRewards = registry
            .SchemaFor<ClassDefinition>()
            .Fields.Single(static f => f.Name == "LevelRewards")
            .ListColumns.Single(static c => c.Name == "Effects")
            .NestedColumns.Single(static c => c.Name == "Kind");
        Assert.Contains(classRewards.Options!, OptionName("test.spark"));

        static Predicate<object> OptionName(string name) =>
            option =>
                string.Equals(
                    option.GetType().GetProperty("Name")?.GetValue(option) as string,
                    name,
                    StringComparison.Ordinal
                );
    }
}

/// <summary>A custom effect used to prove record and class forms show module vocabulary entries.</summary>
public sealed record TestSparkEffect : Effect
{
    /// <summary>The spark type key.</summary>
    public override string Type => "test.spark";
}

/// <summary>A custom condition used to prove record forms show module vocabulary entries.</summary>
public sealed record TestSunnyCondition : Condition
{
    /// <summary>The condition type key.</summary>
    public override string Type => "test.sunny";

    /// <inheritdoc />
    public override string Describe() => "Is sunny";
}

/// <summary>A module-style definition used to prove the automatic reflected form works.</summary>
public sealed record TestOreDefinition : Definition<TestOreDefinition>
{
    /// <summary>The experience granted when the ore is mined.</summary>
    public required int Experience { get; init; }

    /// <summary>The mining level required to mine it.</summary>
    public int RequiredLevel { get; init; } = 1;

    /// <summary>The item the ore drops, or <see langword="null"/>.</summary>
    public ContentId<ItemDefinition>? Drop { get; init; }
}
