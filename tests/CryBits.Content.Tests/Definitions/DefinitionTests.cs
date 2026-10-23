using System.Reflection;
using System.Runtime.CompilerServices;
using CryBits.Content.Assets;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;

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

            Assert.Contains(
                typeof(IsExternalInit),
                setter.ReturnParameter.GetRequiredCustomModifiers());
        }

        Assert.Empty(definitionType.GetFields(BindingFlags.Public | BindingFlags.Instance));
    }

    /// <summary>A class definition preserves every configured value.</summary>
    [Fact]
    public void Class_definition_preserves_values()
    {
        var definition = DefinitionTestData.CreateClass();

        Assert.Equal(DefinitionTestData.ClassId, definition.Id);
        Assert.Equal("class.warrior.name", definition.Name.Value);
        Assert.Equal("class.warrior.description", definition.Description?.Value);
        Assert.Equal(DefinitionTestData.AssetId, definition.Sprite);
        Assert.Equal(Gender.Unisex, definition.AllowedGenders);
        Assert.Equal(new StatBlock(5, 4, 3, 2, 1), definition.BaseStats);
        Assert.Equal(new Vitals(100, 50, 100, 50), definition.BaseVitals);
        Assert.Single(definition.StartingItems);
        Assert.Equal(DefinitionTestData.ItemId, definition.StartingItems[0].Item);
        Assert.Equal(3, definition.StartingItems[0].Amount);
        Assert.Equal(DefinitionTestData.MapId, definition.StartMap);
        Assert.Equal(new TilePosition(10, 20), definition.StartPosition);
        Assert.Equal(Direction.Down, definition.StartDirection);
    }

    /// <summary>An item definition preserves optional references and collection data.</summary>
    [Fact]
    public void Item_definition_preserves_values()
    {
        var definition = DefinitionTestData.CreateItem();

        Assert.Equal(ItemKind.Consumable, definition.Kind);
        Assert.True(definition.Stackable);
        Assert.Equal(99, definition.MaxStack);
        Assert.Null(definition.EquipSlot);
        Assert.Null(definition.RequiredClass);
        Assert.Equal(25, definition.Price);
        Assert.Single(definition.Modifiers);
        Assert.Equal(new AttributeModifier(AttributeKind.Intelligence, 2), definition.Modifiers[0]);
        Assert.Single(definition.PotionEffects);
        Assert.Equal(new PotionEffect(VitalKind.Hp, 30, 0), definition.PotionEffects[0]);
    }

    /// <summary>An NPC definition preserves optional references and collection data.</summary>
    [Fact]
    public void Npc_definition_preserves_values()
    {
        var definition = DefinitionTestData.CreateNpc();

        Assert.Equal(NpcBehavior.Aggressive, definition.Behavior);
        Assert.Equal(4, definition.AggroRangeTiles);
        Assert.Equal(8, definition.MovementSpeed);
        Assert.Null(definition.Shop);
        Assert.Single(definition.Drops);
        Assert.Equal(500, definition.Drops[0].ChancePerMille);
        Assert.Equal(30, definition.RespawnSeconds);
    }

    /// <summary>The description is the only optional base member.</summary>
    [Fact]
    public void Description_is_optional()
    {
        var withDescription = DefinitionTestData.CreateClass();
        var withoutDescription = withDescription with { Description = null };

        Assert.NotNull(withDescription.Description);
        Assert.Null(withoutDescription.Description);
    }

    /// <summary>A <c>with</c> expression returns a new instance and never mutates the original.</summary>
    [Fact]
    public void With_expression_does_not_mutate_original()
    {
        var original = DefinitionTestData.CreateClass();
        var renamed = original with { Name = new LocalizationKey("class.mage.name") };

        Assert.NotSame(original, renamed);
        Assert.Equal("class.warrior.name", original.Name.Value);
        Assert.Equal("class.mage.name", renamed.Name.Value);
        Assert.Equal(original.Id, renamed.Id);
    }

    /// <summary>Omitted collections become empty arrays instead of default arrays.</summary>
    [Fact]
    public void Collection_defaults_are_empty()
    {
        var definition = new ItemDefinition
        {
            Id = DefinitionTestData.ItemId,
            Name = new LocalizationKey("item.empty.name"),
            Icon = DefinitionTestData.AssetId,
            Kind = ItemKind.Material,
            Stackable = false,
            MaxStack = 1,
            Price = 1,
        };

        Assert.False(definition.Modifiers.IsDefault);
        Assert.Empty(definition.Modifiers);
        Assert.False(definition.PotionEffects.IsDefault);
        Assert.Empty(definition.PotionEffects);

        var npc = DefinitionTestData.CreateNpc() with { Drops = [] };
        Assert.False(npc.Drops.IsDefault);
        Assert.Empty(npc.Drops);

        var shop = DefinitionTestData.CreateShop() with { Items = [] };
        Assert.False(shop.Items.IsDefault);
        Assert.Empty(shop.Items);

        var tileset = DefinitionTestData.CreateTileset() with { Tiles = [] };
        Assert.False(tileset.Tiles.IsDefault);
        Assert.Empty(tileset.Tiles);

        var characterClass = DefinitionTestData.CreateClass() with { StartingItems = [] };
        Assert.False(characterClass.StartingItems.IsDefault);
        Assert.Empty(characterClass.StartingItems);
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

    /// <summary>A tileset definition carries the shared map tile flags unchanged.</summary>
    [Fact]
    public void Tileset_definition_preserves_tile_flags()
    {
        var definition = DefinitionTestData.CreateTileset();

        Assert.Equal(DefinitionTestData.AssetId, definition.Texture);
        Assert.Equal(32, definition.TileWidth);
        Assert.Equal(32, definition.TileHeight);
        Assert.Equal(2, definition.Tiles.Length);

        var blocked = definition.Tiles[1];
        Assert.True(blocked.Blocked);
        Assert.Equal(TileFlags.FlipX | TileFlags.Autotile, blocked.Flags);
        Assert.Equal(1, blocked.Index);
        Assert.Equal(32, blocked.SourceX);
    }

    /// <summary>Small value definitions preserve their fields.</summary>
    [Fact]
    public void Value_definitions_preserve_fields()
    {
        var statBlock = new StatBlock(1, 2, 3, 4, 5);
        var vitals = new Vitals(1, 2, 3, 4);
        var loot = new LootEntry(DefinitionTestData.ItemId, 250, 1, 3);
        var stack = new ItemStackDefinition(DefinitionTestData.ItemId, 7);
        var shopItem = new ShopItem(DefinitionTestData.ItemId, 10, 5);

        Assert.Equal(5, statBlock.Will);
        Assert.Equal(4, vitals.MaxMp);
        Assert.Equal(250, loot.ChancePerMille);
        Assert.Equal(7, stack.Amount);
        Assert.Equal(5, shopItem.SellPrice);
        Assert.Equal(StatBlock.Zero, new StatBlock(0, 0, 0, 0, 0));
    }

    /// <summary>The gender flag combination covers both genders.</summary>
    [Fact]
    public void Gender_flags_compose()
    {
        Assert.Equal(Gender.Unisex, Gender.Male | Gender.Female);
        Assert.True(Gender.Unisex.HasFlag(Gender.Male));
        Assert.True(Gender.Unisex.HasFlag(Gender.Female));
        Assert.False(Gender.Male.HasFlag(Gender.Female));
    }
}
