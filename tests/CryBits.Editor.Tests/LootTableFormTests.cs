using CryBits.Content.Definitions.Items;
using CryBits.Content.Pipeline.Session;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Tests;

/// <summary>Editing the rows of a loot table in its form is what gets saved.</summary>
public sealed class LootTableFormTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public void A_row_weight_table_item_and_condition_are_saved_from_the_form()
    {
        var table = Tables().Single(static table => table.Name.Value == "loot.common_finds.name");
        var rare = table.Entries[2].Table!.Value;

        var changed = Edit(table.Id, (form, rows) =>
        {
            var columns = form.Field("Entries").ListColumns!;
            int Column(string name) => columns.ToList().FindIndex(column => column.Name == name);
            rows[1][Column("Weight")] = 33;
            rows[1][Column("Item")] = ReferenceChoice.None;
            rows[1][Column("Table")] = columns[Column("Table")]
                .Choices!.Single(choice => choice.Id == rare.Value.ToString("D"));
        });

        Assert.Equal(33, changed.Entries[1].Weight);
        Assert.Null(changed.Entries[1].Item);
        Assert.Equal(rare, changed.Entries[1].Table);

        var conditional = Edit(table.Id, (form, rows) =>
        {
            var columns = form.Field("Entries").ListColumns!.ToList();
            var index = columns.FindIndex(column => column.Name == "Conditions");
            var nested = columns[index].NestedColumns!;
            rows[0][index] = new PropertyGridListValue([
                new PropertyGridListRow([.. nested.Select(static column => column.DefaultValue)]),
            ]);
        });

        var condition = Assert.Single(conditional.Entries[0].Conditions);

        var kept = Edit(table.Id, static (_, rows) => rows[0][2] = 81);
        Assert.Equal(81, kept.Entries[0].Weight);
        Assert.Equal(condition, Assert.Single(kept.Entries[0].Conditions));
    }

    private IReadOnlyList<LootTableDefinition> Tables() =>
        [.. EditorProjects.Open(_game).Snapshot.Definitions.LootTables.Items];

    private LootTableDefinition Edit(ContentId<LootTableDefinition> id, Action<DefinitionForm, List<object?[]>> change)
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(
            folder.Snapshot,
            new FakeContentStore { BaseSnapshot = folder.Snapshot }
        );
        var form = new DefinitionForm(typeof(LootTableDefinition), DefinitionFormRegistry.Default, session);
        form.LoadExisting(Tables().Single(table => table.Id == id));
        var field = form.Field("Entries");
        var value = (PropertyGridListValue)field.Getter(form.Record!)!;
        var rows = value.Rows.Select(static row => (object?[])row.Values.Clone()).ToList();
        change(form, rows);
        form.SetValue(
            "Entries",
            new PropertyGridListValue([.. rows.Select(static row => new PropertyGridListRow(row))])
        );
        Assert.True(session.TryGetDraftSnapshot(out var draft));
        folder.Save(draft!);
        return Tables().Single(table => table.Id == id);
    }
}
