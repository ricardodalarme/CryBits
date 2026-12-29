using CryBits.Client.World;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Localization;
using CryBits.Core.Ids;
using CryBits.Rendering.DrawLists;

namespace CryBits.Client.Tests.World;

/// <summary>Covers rarity drop sound and ground light resolution.</summary>
public sealed class RarityFeedbackTests
{
    [Fact]
    public void Rarity_drop_sound_and_ground_light_follow_the_item_rarity()
    {
        var snapshot = ClientContentFixture.ItemSnapshot();
        var sound = new AssetId(Guid.Parse("f7777777-7777-4777-8777-777777777777"));
        var definitions = snapshot.Definitions with
        {
            Rarities = new DefinitionCatalog<RarityDefinition>([
                new RarityDefinition
                {
                    Id = ClientContentFixture.RareRarity,
                    Key = "rare",
                    Name = new LocalizationKey("rarity.rare.name"),
                    Color = new LookTint(20, 40, 60),
                    DropSound = sound,
                    GroundLight = 128,
                },
            ]),
        };
        var item = definitions.Items.Get(ClientContentFixture.Sword);

        Assert.Equal(sound, RarityFeedback.DropSound(definitions, item));
        Assert.Equal(128, RarityFeedback.GroundLightRadius(definitions, item));
        Assert.Equal(new Rgba(20, 40, 60, 48), RarityFeedback.GroundLightColor(definitions, item));
    }
}
