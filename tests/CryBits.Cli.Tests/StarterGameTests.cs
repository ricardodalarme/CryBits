using CryBits.Client.Screens;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Reading;
using CryBits.Contracts.Commands;
using CryBits.Core.Ids;

namespace CryBits.Cli.Tests;

public sealed class StarterGameTests
{
    [Fact]
    public void The_starter_game_builds_with_the_content_cli_into_a_playable_world()
    {
        var sample = SampleRoot();
        var output = Directory.CreateTempSubdirectory("crybits-starter-").FullName;
        try
        {
            var outcome = new ContentBuildService().Build(
                sample,
                ContentBuildService.DefaultAssetRoot(sample),
                output,
                default
            );

            Assert.Empty(outcome.Diagnostics);
            Assert.True(outcome.Success);
            var bundle = Path.Combine(output, ContentBuildService.GameBundleFileName);
            var read = ContentBundleSnapshotReader.Read(
                File.ReadAllBytes(bundle),
                ContentSchemaIdentity.Compute(ContentSchemaVersion.Current)
            );
            var game = read.Snapshot!;

            Assert.Equal(4, game.Maps.Count);
            Assert.All(game.Maps.Items, map => Assert.NotEmpty(map.Definition.Warps));
            var village = game.Maps.Get(new MapId(Guid.Parse("db9435c7-ef10-5a47-90c7-5de774dbf274")));
            var cave = game.Maps.Get(new MapId(Guid.Parse("ec8d132b-6338-5312-8430-17c415502d7f")));
            Assert.NotNull(village.Definition.Environment.Music);
            Assert.NotNull(cave.Definition.Environment.Music);
            Assert.NotEqual(village.Definition.Environment.Music, cave.Definition.Environment.Music);
            Assert.NotNull(village.Definition.Environment.AmbientSound);
            Assert.NotNull(cave.Definition.Environment.AmbientSound);
            Assert.NotEqual(village.Definition.Environment.AmbientSound, cave.Definition.Environment.AmbientSound);
            Assert.NotNull(village.Definition.Environment.StepSound);
            Assert.NotNull(cave.Definition.Environment.StepSound);
            Assert.NotEqual(village.Definition.Environment.StepSound, cave.Definition.Environment.StepSound);
            var storm = game.Definitions.Weathers.Get(
                new ContentId<WeatherDefinition>(Guid.Parse("5eaa0000-0000-4000-8000-000000000003"))
            );
            Assert.NotNull(storm.Sound);
            Assert.NotNull(storm.Thunder);
            Assert.Equal(4, game.Definitions.Classes.Items.Count);
            Assert.Equal(31, game.Definitions.Items.Items.Count);
            Assert.Equal(9, game.Definitions.Spells.Items.Count);
            Assert.Equal(5, game.Definitions.Statuses.Items.Count);
            Assert.Contains(game.Definitions.Statuses.Items, status => status.Key == "detect_traps");
            var snare = Assert.Single(game.Definitions.Areas.Items, area =>
                area.Name.Value == "area.hunters_snare.name"
            );
            Assert.True(snare.IsTrap);
            Assert.Equal(2, snare.MaxPerOwner);
            Assert.Equal("detect_traps", snare.DetectionStatusKey);
            Assert.Equal(2, game.Definitions.Summons.Items.Count);
            var wolf = Assert.Single(game.Definitions.Summons.Items, summon =>
                summon.Name.Value == "summon.spirit_wolf.name"
            );
            Assert.Equal(SummonOrder.Follow, wolf.Order);
            Assert.Equal(1, wolf.MaxPerOwner);
            Assert.Equal(900, wolf.DurationTicks);
            var turret = Assert.Single(game.Definitions.Summons.Items, summon =>
                summon.Name.Value == "summon.stone_turret.name"
            );
            Assert.Equal(SummonOrder.Stay, turret.Order);
            var wolfSpell = Assert.Single(game.Definitions.Spells.Items, spell => spell.Key == "summon_wolf");
            var summonEffect = Assert.IsType<SummonEffect>(Assert.Single(wolfSpell.Effects));
            Assert.Equal(wolf.Id, summonEffect.Summon);
            Assert.Single(game.Definitions.Shops.Items);
            Assert.Equal(8, game.Definitions.Npcs.Items.Count(npc => npc.Behavior == NpcBehavior.Aggressive));
            Assert.Single(game.Definitions.Npcs.Items, npc => npc.Shop is not null);

            // The sample potions are authored through the shared effect registry, not a special type.
            var healthPotion = game.Definitions.Items.Get(
                new ContentId<ItemDefinition>(Guid.Parse("3f3fbc82-1cc1-57c1-8981-958a3893510d"))
            );
            var greaterPotion = game.Definitions.Items.Get(
                new ContentId<ItemDefinition>(Guid.Parse("32e02faa-524d-5750-9661-d9718adeb94f"))
            );
            var shimmer = new PlayVisualEffect(
                new ContentId<VisualEffectDefinition>(Guid.Parse("e27f0000-0000-4000-8000-000000000001"))
            );
            Assert.Equal([new HealEffect(40), shimmer], healthPotion.Effects);
            Assert.Equal([new HealEffect(120), shimmer], greaterPotion.Effects);
            var effect = game.Definitions.VisualEffects.Get(shimmer.Visual);
            Assert.Equal(
                [VisualEffectAnchor.Feet, VisualEffectAnchor.Center],
                effect.Particles.Select(static group => group.Anchor)
            );
            Assert.Equal(-10, effect.Particles[0].Gravity);
            Assert.NotNull(effect.Sound);
            Assert.Equal(["en", "pt-BR"], game.Localization.SortedLocales);

            // The sample defines Luck and Stamina, two ring slots, fire damage and a fire-weak slime.
            Assert.Contains(game.Definitions.Stats.Items, stat => stat.Key == "luck");
            Assert.Contains(game.Definitions.Stats.Items, stat => stat.Key == "stamina");
            Assert.Contains(game.Definitions.Stats.Items, stat =>
                stat.Key == "max_stamina" && stat.Formula is not null
            );
            var ringSlot = Assert.Single(game.Definitions.EquipmentSlots.Items, slot => slot.Key == "ring");
            Assert.Equal(2, ringSlot.Copies);
            var fire = Assert.Single(game.Definitions.DamageTypes.Items, damage => damage.Key == "fire");
            var slime = game.Definitions.Npcs.Get(
                new ContentId<NpcDefinition>(Guid.Parse("c4a2aed2-42c6-56f3-be6f-ed2cc8f98770"))
            );
            var resistance = Assert.Single(slime.Resistances);
            Assert.Equal(fire.Id, resistance.Type);
            Assert.Equal(-1000, resistance.PerMille);
            var staff = game.Definitions.Items.Get(
                new ContentId<ItemDefinition>(Guid.Parse("8952676e-bfd0-52b4-b492-ee14bbba8823"))
            );
            Assert.Equal(fire.Id, staff.DamageType);
            Assert.All(game.Localization.SortedLocales, locale =>
                Assert.Equal(
                    game.Localization.Locales["en"].EntriesSortedByKey.Length,
                    game.Localization.Locales[locale].EntriesSortedByKey.Length
                )
            );
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    /// <summary>Every refusal with player words has English and Portuguese text in the sample game.</summary>
    [Fact]
    public void Every_refusal_with_words_has_sample_text_in_both_locales()
    {
        var sample = SampleRoot();
        var locales = new[] { "en", "pt-BR" }
            .Select(locale =>
                System.Text.Json.JsonDocument.Parse(
                    File.ReadAllText(Path.Combine(sample, "localization", locale + ".json"))
                )
            )
            .ToArray();
        try
        {
            foreach (var reason in Enum.GetValues<CommandRejectionReason>())
            {
                if (Refusals.Refusal(reason) is null)
                {
                    continue;
                }

                var key = Refusals.Key(reason);
                Assert.False(string.IsNullOrWhiteSpace(key));
                foreach (var locale in locales)
                {
                    Assert.True(
                        locale.RootElement.GetProperty("entries").TryGetProperty(key, out var text)
                            && !string.IsNullOrWhiteSpace(text.GetString()),
                        $"Missing sample localization key '{key}' for {reason}."
                    );
                }
            }
        }
        finally
        {
            foreach (var locale in locales)
            {
                locale.Dispose();
            }
        }
    }

    [Fact]
    public void Every_starter_game_image_and_sound_has_a_recorded_source()
    {
        var sample = SampleRoot();
        var recorded = File.ReadAllText(Path.Combine(sample, "ASSETS.md"));

        Assert.All(
            Directory
                .EnumerateFiles(Path.Combine(sample, "assets"), "*", SearchOption.AllDirectories)
                .Concat(Directory.EnumerateFiles(Path.Combine(sample, "audio")))
                .Where(static file => !Path.GetFileName(file).StartsWith('.')),
            file =>
                Assert.Contains(
                    Path.GetRelativePath(sample, file).Replace('\\', '/'),
                    recorded,
                    StringComparison.Ordinal
                )
        );
    }

    private static string SampleRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var candidate = Path.Combine(folder.FullName, "samples", "StarterGame");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("samples/StarterGame was not found above the test output.");
    }
}
