using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.PropertyGrid.Controls;
using Avalonia.VisualTree;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Session;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Panels.Properties;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Tests;

/// <summary>Round-trips class looks and item appearance through the forms and definition JSON.</summary>
public sealed class DefinitionLookEditorTests
{
    private static readonly ContentId<LookDefinition> LookId = new(Guid.Parse("33333333-0000-4000-8000-000000000033"));

    private static readonly LocalizationKey LookName = new("class.test.look");

    [Fact]
    public void ClassForm_LoadsEditsReordersAndAddsLooksAndLayers()
    {
        var snapshot = SnapshotWithLookAndAppearance();
        var classDefinition = snapshot.Definitions.Classes.Get(EditorTestData.ClassId);
        using var session = new ProjectSession(snapshot, new FakeContentStore { BaseSnapshot = snapshot });
        var form = new DefinitionForm(typeof(ClassDefinition), DefinitionFormRegistry.Default, session);
        form.LoadExisting(classDefinition);

        var looks = Assert.IsType<PropertyGridListValue>(form.GetValue("Looks"));
        var lookRow = Assert.Single(looks.Rows);
        Assert.Equal(LookId.Value.ToString("D"), lookRow.Values[0]);
        Assert.Equal("Test Look", lookRow.Values[1]);
        var layers = Assert.IsType<PropertyGridListValue>(lookRow.Values[2]);
        Assert.Equal(2, layers.Rows.Count);
        Assert.Equal(LookLayerRole.Body, layers.Rows[0].Values[0]);
        Assert.Equal(
            EditorTestData.TextureId.Value.ToString("D"),
            Assert.IsType<ReferenceChoice>(layers.Rows[0].Values[1]).Id
        );
        Assert.Equal(LookLayerRole.Hair, layers.Rows[1].Values[0]);
        Assert.Equal("#ff8000ff", layers.Rows[1].Values[3]);
        Assert.Equal("-1,10,10,10", layers.Rows[1].Values[4]);

        // Swap the two layers and change the hair tint and sheet.
        var hair = new PropertyGridListRow([.. layers.Rows[1].Values]);
        hair.Values[1] = new ReferenceChoice(EditorTestData.IconId.Value.ToString("D"), "icon");
        hair.Values[3] = "#00ff00ff";
        var body = new PropertyGridListRow([.. layers.Rows[0].Values]);
        var reordered = new PropertyGridListValue([hair, body]);
        var editedLook = new PropertyGridListRow([lookRow.Values[0], lookRow.Values[1], reordered]);
        var editedLooks = new PropertyGridListValue([editedLook]);
        form.SetValue("Looks", editedLooks);

        Assert.True(session.TryGetDraftSnapshot(out var draft));
        var updated = draft!.Definitions.Classes.Get(EditorTestData.ClassId);
        var look = Assert.Single(updated.Looks);
        Assert.Equal(LookId, look.Id);
        Assert.Equal(LookLayerRole.Hair, look.Layers[0].Role);
        Assert.Equal(EditorTestData.IconId, look.Layers[0].Sheet);
        Assert.Equal(new LookTint(0, 255, 0, 255), look.Layers[0].Tint);
        Assert.Equal(LookLayerRole.Body, look.Layers[1].Role);

        // Add a second look with a new layer; the form assigns a fresh identity.
        var newLayer = new PropertyGridListRow([
            LookLayerRole.Boots,
            new ReferenceChoice(EditorTestData.TextureId.Value.ToString("D"), "tiles"),
            30,
            "",
            "",
        ]);
        var newLook = new PropertyGridListRow([string.Empty, "Second look", new PropertyGridListValue([newLayer])]);
        form.SetValue("Looks", new PropertyGridListValue([editedLook, newLook]));

        Assert.True(session.TryGetDraftSnapshot(out draft));
        updated = draft!.Definitions.Classes.Get(EditorTestData.ClassId);
        Assert.Equal(2, updated.Looks.Length);
        var added = updated.Looks[1];
        Assert.False(added.Id.IsEmpty);
        Assert.NotEqual(LookId, added.Id);
        var addedLayer = Assert.Single(added.Layers);
        Assert.Equal(LookLayerRole.Boots, addedLayer.Role);
        Assert.Equal(EditorTestData.TextureId, addedLayer.Sheet);
        Assert.Equal(30, addedLayer.Order);

        // Remove a layer from the added look.
        form.SetValue(
            "Looks",
            new PropertyGridListValue([
                editedLook,
                new PropertyGridListRow([added.Id.Value.ToString("D"), "Second look", new PropertyGridListValue([])]),
            ])
        );
        Assert.True(session.TryGetDraftSnapshot(out draft));
        Assert.Empty(draft!.Definitions.Classes.Get(EditorTestData.ClassId).Looks[1].Layers);
    }

    [Fact]
    public void ItemForm_PreservesAndEditsAppearanceLayersAndHiddenRoles()
    {
        var snapshot = SnapshotWithLookAndAppearance();
        var item = snapshot.Definitions.Items.Get(EditorTestData.ItemId);
        using var session = new ProjectSession(snapshot, new FakeContentStore { BaseSnapshot = snapshot });
        var form = new DefinitionForm(typeof(ItemDefinition), DefinitionFormRegistry.Default, session);
        form.LoadExisting(item);

        Assert.Equal(true, form.GetValue("Appearance"));
        var addLayers = Assert.IsType<PropertyGridListValue>(form.GetValue("Appearance.AddLayers"));
        var layerRow = Assert.Single(addLayers.Rows);
        Assert.Equal(LookLayerRole.Weapon, layerRow.Values[0]);
        Assert.Equal(
            EditorTestData.TextureId.Value.ToString("D"),
            Assert.IsType<ReferenceChoice>(layerRow.Values[1]).Id
        );
        Assert.Equal(20, layerRow.Values[2]);
        var hidden = Assert.IsType<PropertyGridListValue>(form.GetValue("Appearance.HideRoles"));
        Assert.Equal(LookLayerRole.Hair, Assert.Single(hidden.Rows).Values[0]);

        // Edit the added layer's tint and add a second hidden role.
        var editedLayer = new PropertyGridListRow([.. layerRow.Values]);
        editedLayer.Values[3] = "#336699ff";
        form.SetValue("Appearance.AddLayers", new PropertyGridListValue([editedLayer]));
        form.SetValue(
            "Appearance.HideRoles",
            new PropertyGridListValue([
                new PropertyGridListRow([LookLayerRole.Hair]),
                new PropertyGridListRow([LookLayerRole.Helmet]),
            ])
        );

        Assert.True(session.TryGetDraftSnapshot(out var draft));
        var updated = draft!.Definitions.Items.Get(EditorTestData.ItemId);
        Assert.NotNull(updated.Appearance);
        var weapon = Assert.Single(updated.Appearance!.AddLayers);
        Assert.Equal(LookLayerRole.Weapon, weapon.Role);
        Assert.Equal(new LookTint(0x33, 0x66, 0x99, 255), weapon.Tint);
        Assert.Equal([LookLayerRole.Hair, LookLayerRole.Helmet], updated.Appearance.HideRoles.ToArray());

        // Clearing the appearance removes it, and enabling it again creates an empty override.
        form.SetValue("Appearance", false);
        Assert.True(session.TryGetDraftSnapshot(out draft));
        Assert.Null(draft!.Definitions.Items.Get(EditorTestData.ItemId).Appearance);

        form.SetValue("Appearance", true);
        Assert.True(session.TryGetDraftSnapshot(out draft));
        Assert.NotNull(draft!.Definitions.Items.Get(EditorTestData.ItemId).Appearance);
        Assert.Empty(draft.Definitions.Items.Get(EditorTestData.ItemId).Appearance!.AddLayers);
    }

    [Fact]
    public void ProjectFolder_Save_KeepsClassGrowthEditedInTheForm()
    {
        var game = StarterGameCopy.Create();
        try
        {
            var folder = EditorProjects.Open(game);
            var paladin = folder.Snapshot.Definitions.Classes.Items.Single(static candidate =>
                candidate.ParentClass is not null
            );
            using var session = new ProjectSession(
                folder.Snapshot,
                new FakeContentStore { BaseSnapshot = folder.Snapshot }
            );
            var form = new DefinitionForm(typeof(ClassDefinition), DefinitionFormRegistry.Default, session);
            form.LoadExisting(paladin);

            form.SetValue("ExperienceTable", "100, 250, 900");
            form.SetValue("StatPointsPerLevel", 2);
            form.SetValue("RequiredLevel", 15);

            Assert.True(session.TryGetDraftSnapshot(out var draft));
            folder.Save(draft!);
            var saved = EditorProjects.Open(game).Snapshot.Definitions.Classes.Get(paladin.Id);

            Assert.Equal([100L, 250L, 900L], saved.ExperienceTable);
            Assert.Equal(2, saved.StatPointsPerLevel);
            Assert.Equal(15, saved.RequiredLevel);
            Assert.True(saved.Locked);
            Assert.Equal(paladin.ParentClass, saved.ParentClass);
            Assert.Equal(paladin.Modifiers, saved.Modifiers);
            Assert.Equal(
                paladin.LevelRewards.Select(static r => (r.Level, r.StatPoints)),
                saved.LevelRewards.Select(static r => (r.Level, r.StatPoints))
            );
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [Fact]
    public void ProjectFolder_Save_RoundTripsExistingLooksAndAppearance()
    {
        var game = StarterGameCopy.Create();
        try
        {
            var folder = EditorProjects.Open(game);
            var classDefinition = folder.Snapshot.Definitions.Classes.Items.First(static candidate =>
                candidate.Looks.Length > 0
            );
            var item = folder.Snapshot.Definitions.Items.Items.First(static candidate =>
                candidate.Appearance is not null
            );
            var expectedLook = classDefinition.Looks[0];
            var expectedAppearance = item.Appearance!;
            using var session = new ProjectSession(
                folder.Snapshot,
                new FakeContentStore { BaseSnapshot = folder.Snapshot }
            );
            var classForm = new DefinitionForm(typeof(ClassDefinition), DefinitionFormRegistry.Default, session);
            var itemForm = new DefinitionForm(typeof(ItemDefinition), DefinitionFormRegistry.Default, session);
            classForm.LoadExisting(classDefinition);
            itemForm.LoadExisting(item);

            // Edit one layer tint and one hidden role; both classes keep every other look/appearance field.
            var looks = Assert.IsType<PropertyGridListValue>(classForm.GetValue("Looks"));
            var firstLook = new PropertyGridListRow([.. looks.Rows[0].Values]);
            var layers = Assert.IsType<PropertyGridListValue>(firstLook.Values[2]);
            var layerRows = layers.Rows.Select(static row => new PropertyGridListRow([.. row.Values])).ToArray();
            layerRows[0].Values[3] = "#123456ff";
            firstLook.Values[2] = new PropertyGridListValue(layerRows);
            classForm.SetValue(
                "Looks",
                new PropertyGridListValue([
                    firstLook,
                    .. looks.Rows.Skip(1).Select(static row => new PropertyGridListRow([.. row.Values])),
                ])
            );

            var hidden = Assert.IsType<PropertyGridListValue>(itemForm.GetValue("Appearance.HideRoles"));
            itemForm.SetValue(
                "Appearance.HideRoles",
                new PropertyGridListValue([
                    .. hidden.Rows.Select(static row => new PropertyGridListRow([.. row.Values])),
                    new PropertyGridListRow([LookLayerRole.Boots]),
                ])
            );

            Assert.True(session.TryGetDraftSnapshot(out var draft));
            var written = folder.Save(draft!);
            Assert.NotEmpty(written);
            Assert.Contains(
                "\"looks\"",
                File.ReadAllText(Path.Combine(game, "definitions", "classes.json")),
                StringComparison.Ordinal
            );
            var itemFile = Directory
                .EnumerateFiles(Path.Combine(game, "definitions"), "*.json")
                .Single(file =>
                    File.ReadAllText(file).Contains(item.Id.Value.ToString("D"), StringComparison.OrdinalIgnoreCase)
                    && File.ReadAllText(file).Contains("\"appearance\"", StringComparison.Ordinal)
                );
            Assert.Contains("\"appearance\"", File.ReadAllText(itemFile), StringComparison.Ordinal);

            var reopened = EditorProjects.Open(game).Snapshot;
            var savedClass = reopened.Definitions.Classes.Get(classDefinition.Id);
            Assert.Equal(classDefinition.Looks.Length, savedClass.Looks.Length);
            Assert.Equal(expectedLook.Id, savedClass.Looks[0].Id);
            Assert.Equal(new LookTint(0x12, 0x34, 0x56, 255), savedClass.Looks[0].Layers[0].Tint);
            Assert.Equal(expectedLook.Layers.Length, savedClass.Looks[0].Layers.Length);

            var savedItem = reopened.Definitions.Items.Get(item.Id);
            Assert.NotNull(savedItem.Appearance);
            Assert.Equal(expectedAppearance.AddLayers.Length, savedItem.Appearance!.AddLayers.Length);
            Assert.Equal(expectedAppearance.AddLayers[0].Sheet, savedItem.Appearance.AddLayers[0].Sheet);
            Assert.Contains(LookLayerRole.Boots, savedItem.Appearance.HideRoles);
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [Fact]
    public Task ClassLookForm_AddsReordersAndPicksSheetsThroughThePropertyGrid() =>
        AvaloniaTestHost.RunAsync(() =>
        {
            var snapshot = SnapshotWithLookAndAppearance();
            using var session = new ProjectSession(snapshot, new FakeContentStore { BaseSnapshot = snapshot });
            using var module = new DefinitionEditorViewModel(assetName: static id => id.Value.ToString("N"));
            module.AttachSession(session);
            module.SelectedKind = ContentType.Of<ClassDefinition>();
            module.SelectedDefinition = module.Definitions.Single();
            var view = new DefinitionModuleView { DataContext = module };
            var window = new Window
            {
                Content = view,
                Width = 1440,
                Height = 2400,
            };
            window.Show();
            AvaloniaTestHost.Pump();

            var grid = Assert.IsType<PropertyGrid>(view.FindControl<PropertyGrid>("DefinitionPropertyGrid"));
            Assert.NotNull(module.Form<ClassDefinition>().GetValue("Looks"));
            var looksControl = LooksControl(grid);

            // Add a second look.
            var addLook = looksControl
                .GetVisualDescendants()
                .OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == "Add Looks");
            addLook.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AvaloniaTestHost.Pump();
            Assert.True(session.TryGetDraftSnapshot(out var draft));
            Assert.Equal(2, draft!.Definitions.Classes.Get(EditorTestData.ClassId).Looks.Length);
            Assert.True(!draft.Definitions.Classes.Get(EditorTestData.ClassId).Looks[1].Id.IsEmpty);

            // Add a layer to the new look and move the existing layers up.
            looksControl = LooksControl(grid);
            var newLayers = looksControl
                .GetVisualDescendants()
                .OfType<DefinitionListControl>()
                .Single(control => AutomationProperties.GetName(control) == "Looks row 2 Layers");
            var addLayer = newLayers
                .GetVisualDescendants()
                .OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == "Add Looks row 2 Layers");
            addLayer.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AvaloniaTestHost.Pump();
            Assert.True(session.TryGetDraftSnapshot(out draft));
            Assert.Single(draft!.Definitions.Classes.Get(EditorTestData.ClassId).Looks[1].Layers);

            looksControl = LooksControl(grid);
            var firstLayers = looksControl
                .GetVisualDescendants()
                .OfType<DefinitionListControl>()
                .Single(control => AutomationProperties.GetName(control) == "Looks row 1 Layers");
            var moveUp = firstLayers
                .GetVisualDescendants()
                .OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == "Move Looks row 1 Layers row 2 up");
            moveUp.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AvaloniaTestHost.Pump();
            Assert.True(session.TryGetDraftSnapshot(out draft));
            var reordered = draft!.Definitions.Classes.Get(EditorTestData.ClassId).Looks[0].Layers;
            Assert.Equal(LookLayerRole.Hair, reordered[0].Role);
            Assert.Equal(LookLayerRole.Body, reordered[1].Role);

            // Pick a different sheet on the moved hair layer.
            looksControl = LooksControl(grid);
            firstLayers = looksControl
                .GetVisualDescendants()
                .OfType<DefinitionListControl>()
                .Single(control => AutomationProperties.GetName(control) == "Looks row 1 Layers");
            var picker = firstLayers
                .GetVisualDescendants()
                .OfType<ReferencePickerControl>()
                .Single(control => AutomationProperties.GetName(control) == "Looks row 1 Layers row 1 Sheet");
            var choose = picker
                .GetVisualDescendants()
                .OfType<Button>()
                .Single(button => AutomationProperties.GetName(button) == "Looks row 1 Layers row 1 Sheet: choose");
            choose.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            AvaloniaTestHost.Pump();
            var popup = picker.GetVisualDescendants().OfType<Popup>().Single();
            var list = popup.Child!.GetVisualDescendants().OfType<ListBox>().Single();
            list.SelectedItem = list.ItemsSource!.Cast<ReferenceChoice>()
                .Single(choice => choice.Id == EditorTestData.IconId.Value.ToString("D"));
            AvaloniaTestHost.Pump();
            Assert.True(session.TryGetDraftSnapshot(out draft));
            Assert.Equal(
                EditorTestData.IconId,
                draft!.Definitions.Classes.Get(EditorTestData.ClassId).Looks[0].Layers[0].Sheet
            );

            window.Close();
            AvaloniaTestHost.Pump();
            return Task.CompletedTask;
        });

    private static DefinitionListControl LooksControl(PropertyGrid grid) =>
        grid.GetVisualDescendants()
            .OfType<DefinitionListControl>()
            .Single(static control => AutomationProperties.GetName(control) == "Looks");

    private static ContentSnapshot SnapshotWithLookAndAppearance()
    {
        var baseSnapshot = EditorTestData.DefinitionBase();
        var definitions = baseSnapshot.Definitions;
        var look = new LookDefinition
        {
            Id = LookId,
            Name = LookName,
            Layers =
            [
                new LookLayer
                {
                    Role = LookLayerRole.Body,
                    Sheet = EditorTestData.TextureId,
                    Order = 0,
                },
                new LookLayer
                {
                    Role = LookLayerRole.Hair,
                    Sheet = EditorTestData.TextureId,
                    Order = 10,
                    Tint = new LookTint(255, 128, 0, 255),
                    DirectionOrder = [-1, 10, 10, 10],
                },
            ],
        };
        var classDefinition = definitions.Classes.Get(EditorTestData.ClassId) with { Looks = [look] };
        var item = definitions.Items.Get(EditorTestData.ItemId) with
        {
            Appearance = new ItemAppearance
            {
                AddLayers =
                [
                    new LookLayer
                    {
                        Role = LookLayerRole.Weapon,
                        Sheet = EditorTestData.TextureId,
                        Order = 20,
                    },
                ],
                HideRoles = [LookLayerRole.Hair],
            },
        };
        var localization = baseSnapshot.Localization;
        if (!localization.HasKey(LookName))
        {
            var entries = localization.Locales["en"].Entries.SetItem(LookName, "Test Look");
            localization = new LocalizationSet(
                localization.Locales.SetItem("en", new LocalizationCatalog("en", entries)),
                localization.FallbackLocale
            );
        }

        return new ContentSnapshot(
            baseSnapshot.Revision,
            baseSnapshot.SchemaVersion,
            new DefinitionSet(
                new DefinitionCatalog<ClassDefinition>([classDefinition]),
                new DefinitionCatalog<ItemDefinition>([item]),
                definitions.Npcs,
                definitions.Shops,
                definitions.Tilesets
            ),
            baseSnapshot.Maps,
            baseSnapshot.Assets,
            baseSnapshot.Rules,
            localization
        );
    }
}
