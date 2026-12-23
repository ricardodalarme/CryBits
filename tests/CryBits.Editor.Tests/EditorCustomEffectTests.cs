using System.Text.Json.Nodes;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Editor.Folders;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Services;
using Xunit;

namespace CryBits.Editor.Tests;

/// <summary>
/// Covers the editor's injection of a module effect registry into folder open, validation, and definition
/// JSON writing.
/// </summary>
public sealed class EditorCustomEffectTests : IDisposable
{
    private static readonly ContentId<ItemDefinition> HealthPotion =
        new(Guid.Parse("3f3fbc82-1cc1-57c1-8981-958a3893510d"));

    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public async Task Custom_effect_survives_folder_open_validation_and_save()
    {
        var path = Path.Combine(_game, "definitions", "items-consumables.json");
        var document = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        document["items"]![0]!.AsObject()["effects"] = JsonNode.Parse(
            """[ { "type": "mygame.custom", "power": 5 } ]""");
        File.WriteAllText(path, document.ToJsonString());
        var registry = EffectRegistry.BuiltIn.Register<EditorCustomEffect>("mygame.custom", new EditorCustomCodec());

        Assert.Throws<ProjectFolderException>(() => ProjectFolder.Open(_game));
        var folder = ProjectFolder.Open(_game, registry);
        Assert.True(folder.Snapshot.Definitions.Items.TryGet(HealthPotion, out var item));
        Assert.Equal(new EditorCustomEffect(5), Assert.Single(item.Effects));

        using var editing = new EditorWorkspaceSession(
            folder.Snapshot,
            new FakeContentStore { BaseSnapshot = folder.Snapshot },
            registry);
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(editing);
        module.SelectedKind = DefinitionEditorKind.Item;
        module.SelectedDefinition = module.Definitions.Single(entry => entry.Id == HealthPotion.Value);
        var form = module.ItemForm;
        Assert.Single(Assert.IsType<PropertyGridListValue>(form.GetValue("Effects")).Rows);
        form.SetValue("Price", item.Price + 1);
        Assert.True(editing.TryGetDraftSnapshot(out var draft));
        Assert.True(draft!.Definitions.Items.TryGet(HealthPotion, out var edited));
        Assert.Equal(item.Price + 1, edited.Price);
        Assert.Equal(new EditorCustomEffect(5), Assert.Single(edited.Effects));
        folder.Save(draft);

        var saved = JsonNode.Parse(File.ReadAllText(path))!["items"]![0]!["effects"]![0]!;
        Assert.Equal("mygame.custom", saved["type"]!.GetValue<string>());
        Assert.Equal(5, saved["power"]!.GetValue<int>());
        var reopened = ProjectFolder.Open(_game, registry);
        Assert.True(reopened.Snapshot.Definitions.Items.TryGet(HealthPotion, out var roundTripped));
        Assert.Equal(new EditorCustomEffect(5), Assert.Single(roundTripped.Effects));

        using var session = new EditorWorkspaceSession(
            reopened.Snapshot,
            new FakeContentStore { BaseSnapshot = reopened.Snapshot },
            registry);
        var validation = await session.ValidateAsync(TestContext.Current.CancellationToken);
        Assert.False(validation.HasErrors);
    }

    private sealed record EditorCustomEffect(int Power) : Effect
    {
        public override string Type => "mygame.custom";
    }

    private sealed class EditorCustomCodec : IEffectCodec<EditorCustomEffect>
    {
        public EffectFields WriteFields(EditorCustomEffect effect) =>
            new EffectFieldsBuilder().AddInt("power", effect.Power).Build();

        public EditorCustomEffect ReadFields(EffectFields fields) => new(fields.GetInt("power"));
    }
}
