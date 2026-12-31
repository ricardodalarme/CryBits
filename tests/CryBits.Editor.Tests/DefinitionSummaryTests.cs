using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Localization;
using CryBits.Content.Pipeline.Session;
using CryBits.Core.Ids;
using CryBits.Editor.Panels.Definitions;

namespace CryBits.Editor.Tests;

public sealed class DefinitionSummaryTests
{
    [Fact]
    public Task ColoredDefinitions_ShowTheirSwatchBesideTheSummary() =>
        AvaloniaTestHost.Run(() =>
        {
            var snapshot = ColoredDefinitions();
            using var session = new ProjectSession(snapshot, new FakeContentStore { BaseSnapshot = snapshot });
            using var module = new DefinitionEditorViewModel(session);
            var window = new Window
            {
                Content = new DefinitionModuleView { DataContext = module },
                Width = 1440,
                Height = 900,
            };
            window.Show();
            AvaloniaTestHost.Pump();

            foreach (var kind in ColoredKinds())
            {
                module.SelectedKind = kind;
                module.SelectedDefinition = module.Definitions.Single();
                AvaloniaTestHost.Pump();

                var swatch = DefinitionScreen.Named<Border>(window, "Definition colour");
                var tint = DefinitionColor(kind, snapshot);
                Assert.Equal(
                    Color.FromRgb(tint.R, tint.G, tint.B),
                    Assert.IsType<SolidColorBrush>(swatch.Background).Color
                );
                AvaloniaTestHost.Screenshot(window, $"definition-summary-{kind.Title}");
            }

            window.Close();
        });

    [Fact]
    public Task ColoredDefinitions_DoNotShowSeparatePreviewPanels() =>
        AvaloniaTestHost.Run(() =>
        {
            var snapshot = ColoredDefinitions();
            using var session = new ProjectSession(snapshot, new FakeContentStore { BaseSnapshot = snapshot });
            using var module = new DefinitionEditorViewModel(session);
            var window = new Window
            {
                Content = new DefinitionModuleView { DataContext = module },
                Width = 1440,
                Height = 900,
            };
            window.Show();
            AvaloniaTestHost.Pump();

            foreach (var kind in ColoredKinds())
            {
                module.SelectedKind = kind;
                module.SelectedDefinition = module.Definitions.Single();
                AvaloniaTestHost.Pump();

                Assert.DoesNotContain(window.GetVisualDescendants().OfType<ItemsControl>(), control =>
                    control.IsEffectivelyVisible && AutomationProperties.GetName(control) == "Preview"
                );
            }

            window.Close();
        });

    private static ContentType[] ColoredKinds() =>
        [
            ContentType.Of<DamageTypeDefinition>(),
            ContentType.Of<VitalDefinition>(),
            ContentType.Of<StaffRoleDefinition>(),
            ContentType.Of<RarityDefinition>(),
        ];

    private static ContentSnapshot ColoredDefinitions()
    {
        var snapshot = EditorTestData.DefinitionBase();
        var name = new LocalizationKey("summary.test.name");
        var id = Guid.Parse("df014ec0-a747-4a56-b7be-d5be8fc998c7");
        return snapshot.WithDefinitions(
            snapshot.Definitions with
            {
                DamageTypes = new DefinitionCatalog<DamageTypeDefinition>([
                    new DamageTypeDefinition
                    {
                        Id = new ContentId<DamageTypeDefinition>(id),
                        Name = name,
                        Key = "fire",
                        Color = new LookTint(12, 34, 56),
                    },
                ]),
                Vitals = new DefinitionCatalog<VitalDefinition>([
                    new VitalDefinition
                    {
                        Id = new ContentId<VitalDefinition>(id),
                        Name = name,
                        Key = "stamina",
                        Color = new LookTint(65, 87, 109),
                    },
                ]),
                StaffRoles = new DefinitionCatalog<StaffRoleDefinition>([
                    new StaffRoleDefinition
                    {
                        Id = new ContentId<StaffRoleDefinition>(id),
                        Name = name,
                        Color = new LookTint(120, 130, 140),
                    },
                ]),
                Rarities = new DefinitionCatalog<RarityDefinition>([
                    new RarityDefinition
                    {
                        Id = new ContentId<RarityDefinition>(id),
                        Name = name,
                        Key = "rare",
                        Color = new LookTint(200, 100, 50),
                    },
                ]),
            }
        );
    }

    private static LookTint DefinitionColor(ContentType kind, ContentSnapshot snapshot) =>
        kind.RecordType == typeof(DamageTypeDefinition)
            ? snapshot.Definitions.Get<DamageTypeDefinition>().Items.Single().Color
        : kind.RecordType == typeof(VitalDefinition) ? snapshot.Definitions.Get<VitalDefinition>().Items.Single().Color
        : kind.RecordType == typeof(StaffRoleDefinition)
            ? snapshot.Definitions.Get<StaffRoleDefinition>().Items.Single().Color
        : snapshot.Definitions.Get<RarityDefinition>().Items.Single().Color;
}
