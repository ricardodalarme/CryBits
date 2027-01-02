using System.Collections;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Core.Ids;

namespace CryBits.Content.Tests.Definitions;

/// <summary>Verifies that definitions are complete, immutable value data.</summary>
public sealed class DefinitionTests
{
    /// <summary>Every definition type must expose only init-only public properties.</summary>
    /// <param name="definitionType">The definition type to inspect.</param>
    [Theory]
    [InlineData(typeof(ClassDefinition))]
    [InlineData(typeof(ItemDefinition))]
    [InlineData(typeof(NpcDefinition))]
    [InlineData(typeof(ShopDefinition))]
    [InlineData(typeof(DialogueDefinition))]
    [InlineData(typeof(QuestDefinition))]
    [InlineData(typeof(TilesetDefinition))]
    [InlineData(typeof(AssetDescriptor))]
    public void Definition_properties_are_init_only(Type definitionType)
    {
        foreach (var property in definitionType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var setter = property.SetMethod;
            if (setter is null)
            {
                continue;
            }

            Assert.Contains(typeof(IsExternalInit), setter.ReturnParameter.GetRequiredCustomModifiers());
        }

        Assert.Empty(definitionType.GetFields(BindingFlags.Public | BindingFlags.Instance));
    }

    /// <summary>A <c>with</c> expression that assigns a default array still yields an empty array.</summary>
    [Fact]
    public void With_default_array_normalizes_to_empty()
    {
        var item = DefinitionTestData.CreateItem() with { Modifiers = default, Effects = default };

        Assert.False(item.Modifiers.IsDefault);
        Assert.Empty(item.Modifiers);
        Assert.False(item.Effects.IsDefault);
        Assert.Empty(item.Effects);

        var npc = DefinitionTestData.CreateNpc() with { Drops = default };
        Assert.False(npc.Drops.IsDefault);
        Assert.Empty(npc.Drops);

        var shop = DefinitionTestData.CreateShop() with { Items = default };
        Assert.False(shop.Items.IsDefault);
        Assert.Empty(shop.Items);

        var tileset = DefinitionTestData.CreateTileset() with { Tiles = default };
        Assert.False(tileset.Tiles.IsDefault);
        Assert.Empty(tileset.Tiles);

        var characterClass = DefinitionTestData.CreateClass() with { StartingItems = default };
        Assert.False(characterClass.StartingItems.IsDefault);
        Assert.Empty(characterClass.StartingItems);
    }

    /// <summary>Every definition collection property is an immutable array.</summary>
    /// <param name="definitionType">The definition type to inspect.</param>
    [Theory]
    [InlineData(typeof(ClassDefinition))]
    [InlineData(typeof(ItemDefinition))]
    [InlineData(typeof(NpcDefinition))]
    [InlineData(typeof(ShopDefinition))]
    [InlineData(typeof(DialogueDefinition))]
    [InlineData(typeof(QuestDefinition))]
    [InlineData(typeof(TilesetDefinition))]
    public void Definition_collections_are_immutable_arrays(Type definitionType)
    {
        var collections = definitionType
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property =>
                property.PropertyType != typeof(string) && typeof(IEnumerable).IsAssignableFrom(property.PropertyType)
            )
            .ToArray();

        Assert.NotEmpty(collections);
        foreach (var property in collections)
        {
            Assert.True(property.PropertyType.IsGenericType, property.Name);
            Assert.Equal(typeof(ImmutableArray<>), property.PropertyType.GetGenericTypeDefinition());
        }
    }

    /// <summary>An optional female sprite accepts null and rejects an empty identity.</summary>
    [Fact]
    public void Optional_female_sprite_accepts_null_and_rejects_empty()
    {
        var definition = DefinitionTestData.CreateClass();
        var withoutFemaleSprite = definition with { FemaleSprite = null };

        Assert.Null(withoutFemaleSprite.FemaleSprite);
        Assert.Throws<ArgumentException>(() =>
        {
            _ = definition with { FemaleSprite = AssetId.Empty };
        });
    }

    /// <summary>Optional parity fields default to absent and reject impossible values.</summary>
    [Fact]
    public void Parity_fields_are_optional_and_validated()
    {
        var npc = DefinitionTestData.CreateNpc() with { Dialogue = null, ExperienceReward = 0 };
        Assert.Null(npc.Dialogue);
        Assert.Equal(0, npc.ExperienceReward);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            _ = DefinitionTestData.CreateNpc() with { ExperienceReward = -1 };
        });

        var item = DefinitionTestData.CreateItem() with { PotionExperience = 0 };
        Assert.Equal(0, item.PotionExperience);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            _ = DefinitionTestData.CreateItem() with { PotionExperience = -1 };
        });
    }

    /// <summary>Duplicate tileset tile indices are detected.</summary>
    [Fact]
    public void Tileset_duplicate_tile_indices_are_detected()
    {
        var unique = DefinitionTestData.CreateTileset();
        Assert.False(unique.HasDuplicateTileIndices());

        var duplicate = unique with
        {
            Tiles =
            [
                new TilesetTile(0, 0, 0, 32, 32, false, TileFlags.None),
                new TilesetTile(0, 32, 0, 32, 32, false, TileFlags.None),
            ],
        };
        Assert.True(duplicate.HasDuplicateTileIndices());

        var single = unique with { Tiles = [new TilesetTile(4, 0, 0, 32, 32, false, TileFlags.None)] };
        Assert.False(single.HasDuplicateTileIndices());

        var empty = unique with { Tiles = default };
        Assert.False(empty.HasDuplicateTileIndices());
    }

    /// <summary>An optional class reference accepts null but rejects an empty identity.</summary>
    [Fact]
    public void Optional_class_reference_accepts_null_and_rejects_empty()
    {
        var definition = DefinitionTestData.CreateItem();
        var withoutClass = definition with { RequiredClass = null };
        var withClass = definition with { RequiredClass = DefinitionTestData.ClassId };

        Assert.Null(withoutClass.RequiredClass);
        Assert.Equal(DefinitionTestData.ClassId, withClass.RequiredClass);
        Assert.Throws<ArgumentException>(() =>
        {
            _ = definition with { RequiredClass = ContentId<ClassDefinition>.Empty };
        });
    }

    /// <summary>An optional shop reference accepts null but rejects an empty identity.</summary>
    [Fact]
    public void Optional_shop_reference_accepts_null_and_rejects_empty()
    {
        var definition = DefinitionTestData.CreateNpc();
        var withoutShop = definition with { Shop = null };
        var withShop = definition with { Shop = DefinitionTestData.ShopId };

        Assert.Null(withoutShop.Shop);
        Assert.Equal(DefinitionTestData.ShopId, withShop.Shop);
        Assert.Throws<ArgumentException>(() =>
        {
            _ = definition with { Shop = ContentId<ShopDefinition>.Empty };
        });
    }
}
