using CryBits.Content.Pipeline.Session;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Properties;
using CryBits.Core.Ids;
using CryBits.Content.Pipeline.Folders;
using CryBits.Editor.Services;
using Xunit;

namespace CryBits.Editor.Tests;

/// <summary>An effect row a maker has just added is already valid.</summary>
public sealed class EditorNewEffectRowTests : IDisposable
{
    private static readonly ContentId<ItemDefinition> HealthPotion =
        new(Guid.Parse("3f3fbc82-1cc1-57c1-8981-958a3893510d"));

    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public async Task A_new_effect_row_validates_as_it_is()
    {
        var folder = EditorProjects.Open(_game);
        using var editing = new ProjectSession(
            folder.Snapshot,
            new FakeContentStore { BaseSnapshot = folder.Snapshot });
        using var module = new DefinitionEditorViewModel();
        module.AttachSession(editing);
        module.SelectedKind = ContentType.Of<ItemDefinition>();
        module.SelectedDefinition = module.Definitions.Single(entry => entry.Id == HealthPotion.Value);
        var form = module.Form<ItemDefinition>();
        var columns = form.Fields.Single(static field => field.Name == "Effects").ListColumns!;
        var rows = Assert.IsType<PropertyGridListValue>(form.GetValue("Effects")).Rows.ToList();

        rows.Add(new PropertyGridListRow([.. columns.Select(static column => column.DefaultValue)]));
        form.SetValue("Effects", new PropertyGridListValue(rows));

        Assert.False((await editing.ValidateAsync(TestContext.Current.CancellationToken)).HasErrors);
        Assert.True(editing.TryGetDraftSnapshot(out var draft));
        Assert.True(draft!.Definitions.Items.TryGet(HealthPotion, out var item));
        Assert.Equal(rows.Count, item.Effects.Length);
        Assert.Equal(0, item.Effects[^1].AreaRadiusTiles);
    }
}
