using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Rules;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Tests;

/// <summary>What an NPC drops, edited in its form and read from the sample.</summary>
public sealed class NpcDropFormTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => TestFolders.Delete(_game);

    [Fact]
    public void A_drop_condition_added_in_the_form_is_saved_and_kept()
    {
        var conditional = Edit(rows =>
        {
            var columns = Columns();
            var index = columns.FindIndex(column => column.Name == "Conditions");
            var nested = columns[index].NestedColumns!;
            rows[0][index] = new PropertyGridListValue([
                new PropertyGridListRow([.. nested.Select(static column => column.DefaultValue)]),
            ]);
        });

        var condition = Assert.Single(conditional.Drops[0].Conditions);

        var chance = Columns().FindIndex(column => column.Name == "ChancePerMille");
        var kept = Edit(rows => rows[0][chance] = 810);

        Assert.Equal(810, kept.Drops[0].ChancePerMille);
        Assert.Equal(condition, Assert.Single(kept.Drops[0].Conditions));
    }

    [Fact]
    public void A_list_to_pick_from_is_saved_from_the_form()
    {
        var before = Slime().Drops[^1];
        var changed = Edit(rows =>
        {
            var columns = Columns();
            var oneOf = columns.FindIndex(column => column.Name == "OneOf");
            var weight = columns[oneOf].NestedColumns!.ToList().FindIndex(column => column.Name == "Weight");
            var choices = (PropertyGridListValue)rows[^1][oneOf]!;
            var first = (object?[])choices.Rows[0].Values.Clone();
            first[weight] = 33;
            rows[^1][oneOf] = new PropertyGridListValue([new PropertyGridListRow(first), .. choices.Rows.Skip(1)]);
            rows[^1][columns.FindIndex(column => column.Name == "Picks")] = 2;
            rows[^1][columns.FindIndex(column => column.Name == "NoRepeats")] = true;
        });

        var drop = changed.Drops[^1];
        Assert.Equal(33, drop.OneOf[0].Weight);
        Assert.Equal(before.OneOf[0].Item, drop.OneOf[0].Item);
        Assert.Equal(before.OneOf.Length, drop.OneOf.Length);
        Assert.Equal((2, true), (drop.Picks, drop.NoRepeats));
    }

    [Fact]
    public void The_test_roll_shows_what_the_sample_slime_really_drops()
    {
        var snapshot = EditorProjects.Open(_game).Snapshot;
        var slime = Slime();

        var tallies = LootTest.Run(10_000, 1, (ref random, results) =>
            LootRoller.Roll(slime, ref random, 1000, null, results)
        );

        var gold = tallies.Single(tally =>
            snapshot.Definitions.Items.Items.Single(item => item.Id == tally.Item).Name.Value == "item.gold.name"
        );
        Assert.Equal(10_000, gold.Uses);
    }

    private NpcDefinition Slime() =>
        EditorProjects
            .Open(_game)
            .Snapshot.Definitions.Npcs.Items.Single(static npc => npc.Name.Value == "npc.slime.name");

    private List<FormColumn> Columns()
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(
            folder.Snapshot,
            new FakeContentStore { BaseSnapshot = folder.Snapshot }
        );
        var form = new DefinitionForm(typeof(NpcDefinition), session, DefinitionFormRegistry.Default);
        form.LoadExisting(Slime());
        return [.. form.Field("Drops").ListColumns!];
    }

    private NpcDefinition Edit(Action<List<object?[]>> change)
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(
            folder.Snapshot,
            new FakeContentStore { BaseSnapshot = folder.Snapshot }
        );
        var form = new DefinitionForm(typeof(NpcDefinition), session, DefinitionFormRegistry.Default);
        form.LoadExisting(Slime());
        var value = (PropertyGridListValue)form.Field("Drops").Getter(form.Record!)!;
        var rows = value.Rows.Select(static row => (object?[])row.Values.Clone()).ToList();
        change(rows);
        form.SetValue("Drops", new PropertyGridListValue([.. rows.Select(static row => new PropertyGridListRow(row))]));
        Assert.True(session.TryGetDraftSnapshot(out var draft));
        folder.Save(draft!);
        return Slime();
    }
}
