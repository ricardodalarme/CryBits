using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Pipeline.Session;
using CryBits.Editor.Panels.Definitions;
using CryBits.Editor.Panels.Definitions.Forms;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Tests;

/// <summary>A field that takes a picture offers no sounds, and the other way around.</summary>
public sealed class AssetFieldTests
{
    [Theory]
    [InlineData(typeof(ItemDefinition), "Icon", false)]
    [InlineData(typeof(SpellDefinition), "Icon", false)]
    [InlineData(typeof(SpellDefinition), "CastSound", true)]
    public void AnAssetField_OffersOnlyTheFilesItTakes(Type type, string field, bool audio)
    {
        var game = StarterGameCopy.Create();
        try
        {
            var snapshot = EditorProjects.Open(game).Snapshot;
            var form = new DefinitionForm(type, EditorTestData.Session());
            form.Sync(snapshot, ContentType.Of(type).Items(snapshot.Definitions).First(), sameId: true);

            var offered = form.ChoicesOf(field)
                .Where(static choice => !choice.IsNone)
                .Select(choice => snapshot.Assets.Items.Single(asset => asset.Id.Value.ToString("D") == choice.Id).Kind)
                .ToList();

            Assert.NotEmpty(offered);
            Assert.All(offered, kind => Assert.Equal(audio, kind is AssetKind.Sound or AssetKind.Music));
        }
        finally
        {
            Directory.Delete(game, recursive: true);
        }
    }

    [Fact]
    public void EveryAssetFieldOfEveryKind_SaysWhichFilesItTakes()
    {
        var session = new ProjectSession(EditorTestData.EmptyBase(), new FakeContentStore());
        using var module = new DefinitionEditorViewModel(session);
        var open = new List<string>();
        var found = 0;

        foreach (var kind in module.Kinds)
        {
            foreach (var field in DefinitionFormRegistry.Default.SchemaFor(kind.RecordType).Fields)
            {
                if (field.ReferenceKind == DefinitionReferenceKind.Asset)
                {
                    Judge(
                        $"{kind.RecordType.Name}.{field.Name}",
                        field.Assets != default || field.AssetKind is not null
                    );
                }

                Columns($"{kind.RecordType.Name}.{field.Name}", field.ListColumns, []);
            }
        }

        Assert.True(found > 20, $"Only {found} asset fields were found.");
        Assert.Equal("", string.Join(";", open));

        void Judge(string name, bool declared)
        {
            found++;
            if (!declared)
            {
                open.Add(name);
            }
        }

        void Columns(string owner, IReadOnlyList<DefinitionListColumn>? columns, ImmutableHashSet<object> seen)
        {
            foreach (var column in columns ?? [])
            {
                var name = $"{owner}.{column.Name}";
                if (column.ReferenceKind == DefinitionReferenceKind.Asset)
                {
                    Judge(name, column.Assets != default || column.AssetKind is not null);
                }

                if (column.NestedColumns is { } nested && !seen.Contains(nested))
                {
                    Columns(name, nested, seen.Add(nested));
                }
            }
        }
    }
}
