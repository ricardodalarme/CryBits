using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Pipeline.Session;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Tests;

/// <summary>The new NPC settings are edited in the form and survive reopening.</summary>
public sealed class NpcFormTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public void Rules_attack_and_variation_survive_saving_and_reopening()
    {
        var npcs = EditorProjects.Open(_game).Snapshot.Definitions.Npcs.Items.ToArray();
        var id = npcs[0].Id;
        var rare = npcs[1].Id;

        var made = Edit(id, form =>
        {
            form.SetValue("Title", "Gatekeeper");
            form.SetValue("Tint", "#80FF80");
            form.SetValue("Unattackable", true);
            form.SetValue("Faction", "town");
            form.SetValue("Enemies", "beasts, bandits");
            form.SetValue("LeashTiles", 9);
            form.SetValue("StartFrom", BehaviorPreset.Coward);
            form.SetValue("Weapon", true);
            form.SetValue("Weapon.RangeTiles", 3);
            form.SelectReference("RareVersion", rare.Value);
            form.SetValue("RareChancePerMille", 50);
        });

        Assert.Equal(BehaviorRules.Preset(BehaviorPreset.Coward).AsEnumerable(), made.Rules);
        Assert.Equal(new LookTint(0x80, 0xFF, 0x80), made.Tint);
        Assert.Equal(
            (true, 9, 3, 50),
            (made.Unattackable, made.LeashTiles, made.Weapon!.RangeTiles, made.RareChancePerMille)
        );
        Assert.Equal(rare, made.RareVersion);
        Assert.Equal("town", made.Faction);
        Assert.Equal(["beasts", "bandits"], made.Enemies.AsEnumerable());
        Assert.NotNull(made.Title);

        var changed = Edit(id, form =>
        {
            var field = form.Field("Rules");
            var rows = ((PropertyGridListValue)field.Getter(form.Record!)!)
                .Rows.Select(static row => (object?[])row.Values.Clone())
                .ToList();
            rows[0][1] = 30;
            rows.RemoveAt(2);
            form.SetValue(
                "Rules",
                new PropertyGridListValue([.. rows.Select(static row => new PropertyGridListRow(row))])
            );
        });

        Assert.Equal(2, changed.Rules.Length);
        Assert.Equal(30, changed.Rules[0].Value);
    }

    private NpcDefinition Edit(ContentId<NpcDefinition> id, Action<DefinitionForm> change)
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(
            folder.Snapshot,
            new FakeContentStore { BaseSnapshot = folder.Snapshot }
        );
        var form = new DefinitionForm(typeof(NpcDefinition), DefinitionFormRegistry.Default, session);
        form.LoadExisting(folder.Snapshot.Definitions.Npcs.Get(id));
        change(form);
        Assert.True(session.TryGetDraftSnapshot(out var draft));
        folder.Save(draft);
        return EditorProjects.Open(_game).Snapshot.Definitions.Npcs.Get(id);
    }
}
