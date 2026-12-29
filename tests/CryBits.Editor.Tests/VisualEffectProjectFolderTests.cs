using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Ids;
using CryBits.Editor.Workspace;

namespace CryBits.Editor.Tests;

/// <summary>A visual effect authored in the editor must come back from the project folder.</summary>
public sealed class VisualEffectProjectFolderTests : IDisposable
{
    private readonly string _game = StarterGameCopy.Create();

    public void Dispose() => Directory.Delete(_game, recursive: true);

    [Fact]
    public async Task A_visual_effect_is_created_changed_and_removed_across_reopening()
    {
        var id = new ContentId<VisualEffectDefinition>(Guid.Parse("e27f0000-0000-4000-8000-0000000000fe"));
        var before = Effects().Count;
        var group = new VisualEffectParticles
        {
            Anchor = VisualEffectAnchor.Beam,
            OffsetY = -3,
            EmitMs = 250,
            Gravity = -40,
            ColorStart = new LookTint(1, 2, 3, 200),
            Follows = true,
            Turns = true,
        };
        var picture = new VisualEffectPicture
        {
            Picture = Effects().SelectMany(static effect => effect.Pictures).First().Picture,
            Columns = 3,
            Depth = VisualEffectDepth.Ground,
            Additive = true,
            Follows = false,
            Turns = true,
            Tint = new LookTint(10, 20, 30, 40),
        };
        var authored = Effects()[0] with
        {
            Id = id,
            Particles = [group],
            Pictures = [picture],
            SoundDelayMs = 120,
            LightRadius = 4,
            LightColor = new LookTint(1, 2, 3),
            LightStartMs = 10,
            LightMs = 250,
            LightFlickers = true,
            ShakePixels = 3,
            ShakeMs = 150,
            FlashOpacity = 30,
            FlashColor = new LookTint(9, 8, 7),
            FlashMs = 90,
            Priority = VisualEffectPriority.High,
            Moment = VisualEffectMoment.LevelUp,
            HitStopMs = 60,
            PushPixels = 4,
            VictimFlashMs = 120,
        };

        await Save(new AddDefinitionEdit<VisualEffectDefinition>(authored));
        var created = Assert.Single(Effects(), effect => effect.Id == id);
        Assert.Equal(group, Assert.Single(created.Particles));
        Assert.Equal(picture, Assert.Single(created.Pictures));
        Assert.Equal(120, created.SoundDelayMs);
        Assert.Equal(authored.Sound, created.Sound);
        Assert.Equal(
            authored with
            {
                Id = id,
                Particles = [],
                Pictures = [],
            },
            created with
            {
                Particles = [],
                Pictures = [],
            }
        );

        await Save(
            new UpdateDefinitionEdit<VisualEffectDefinition>(
                id,
                created with
                {
                    Particles = [group with { Count = 9 }],
                }
            )
        );
        Assert.Equal(9, Effects().Single(effect => effect.Id == id).Particles[0].Count);

        await Save(new RemoveDefinitionEdit<VisualEffectDefinition>(id));
        Assert.Equal(before, Effects().Count);
    }

    [Fact]
    public async Task The_effects_of_spells_weapons_and_statuses_come_back_from_the_folder()
    {
        var effect = Effects()[0].Id;
        var before = EditorProjects.Open(_game).Snapshot.Definitions;
        var spell = before.Get<SpellDefinition>().Items[0] with
        {
            CastingVisual = effect,
            CastVisual = effect,
            ProjectileVisual = effect,
            ImpactVisual = effect,
        };
        var status = before.Get<StatusDefinition>().Items[0] with { Visual = effect };
        var sword = before.Items.Items.First(static item => item.Weapon is not null);
        sword = sword with
        {
            Weapon = sword.Weapon! with { SwingVisual = effect, ProjectileVisual = effect, ImpactVisual = effect },
        };

        await Save(new UpdateDefinitionEdit<SpellDefinition>(spell.Id, spell));
        await Save(new UpdateDefinitionEdit<StatusDefinition>(status.Id, status));
        await Save(new UpdateDefinitionEdit<ItemDefinition>(sword.Id, sword));

        var after = EditorProjects.Open(_game).Snapshot.Definitions;
        var saved = after.Get<SpellDefinition>().Items.Single(value => value.Id == spell.Id);
        Assert.Equal(
            (effect, effect, effect, effect),
            (
                saved.CastingVisual!.Value,
                saved.CastVisual!.Value,
                saved.ProjectileVisual!.Value,
                saved.ImpactVisual!.Value
            )
        );
        Assert.Equal(effect, after.Get<StatusDefinition>().Items.Single(value => value.Id == status.Id).Visual);
        Assert.Equal(sword.Weapon, after.Items.Items.Single(value => value.Id == sword.Id).Weapon);
    }

    private IReadOnlyList<VisualEffectDefinition> Effects() =>
        [.. EditorProjects.Open(_game).Snapshot.Definitions.VisualEffects.Items];

    private async Task Save(WorkspaceEdit edit)
    {
        var folder = EditorProjects.Open(_game);
        using var session = new ProjectSession(folder.Snapshot, new ProjectFolderStore(folder), folder.Effects);
        session.Apply(edit);
        var saved = await session.SaveAsync(TestContext.Current.CancellationToken);
        Assert.Equal(SaveOutcome.Saved, saved.Outcome);
    }
}
