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
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Tilesets;
using CryBits.Content.Localization;
using CryBits.Content.Maps.Tiles;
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

    /// <summary>A class definition preserves every configured value.</summary>
    [Fact]
    public void Class_definition_preserves_values()
    {
        var definition = DefinitionTestData.CreateClass();

        Assert.Equal(DefinitionTestData.ClassId, definition.Id);
        Assert.Equal("class.warrior.name", definition.Name.Value);
        Assert.Equal("class.warrior.description", definition.Description?.Value);
        Assert.Equal(DefinitionTestData.AssetId, definition.Sprite);
        Assert.Equal(DefinitionTestData.OtherAssetId, definition.FemaleSprite);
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
        Assert.Equal(15, definition.PotionExperience);
        Assert.Single(definition.Modifiers);
        Assert.Equal(new AttributeModifier(AttributeKind.Intelligence, 2), definition.Modifiers[0]);
        Assert.Single(definition.Effects);
        Assert.Equal(new HealEffect(30), definition.Effects[0]);
    }

    /// <summary>An NPC definition preserves optional references and collection data.</summary>
    [Fact]
    public void Npc_definition_preserves_values()
    {
        var definition = DefinitionTestData.CreateNpc();

        Assert.Equal(NpcBehavior.Aggressive, definition.Behavior);
        Assert.Equal(4, definition.AggroRangeTiles);
        Assert.Equal(8, definition.MovementSpeed);
        Assert.Equal(40, definition.ExperienceReward);
        Assert.Equal("npc.slime.dialogue", definition.Dialogue?.Value);
        Assert.Null(definition.Shop);
        Assert.Single(definition.Drops);
        Assert.Equal(500, definition.Drops[0].ChancePerMille);
        Assert.Equal(30, definition.RespawnSeconds);
    }

    /// <summary>A dialogue definition preserves its nodes, conditions, choices and references.</summary>
    [Fact]
    public void Dialogue_definition_preserves_values()
    {
        var definition = DefinitionTestData.CreateDialogue();

        Assert.Equal(DefinitionTestData.DialogueId, definition.Id);
        Assert.Equal(2, definition.Nodes.Length);

        var start = definition.Nodes[0];
        Assert.Equal("start", start.Key);
        Assert.Equal("dialogue.shop.greeting", start.Text.Value);
        Assert.Equal(QuestState.Active, start.When.Is);
        Assert.Equal(DefinitionTestData.QuestId, start.When.Quest);
        Assert.Equal(2, start.When.MinLevel);
        Assert.Equal(2, start.Choices.Length);

        var accept = start.Choices[0];
        Assert.Equal("dialogue.shop.accept", accept.Text.Value);
        Assert.Equal("next", accept.Next);
        Assert.Equal(DefinitionTestData.QuestId, accept.StartsQuest);
        Assert.False(accept.OpensShop);
        Assert.Equal(QuestState.Available, accept.When.Is);

        var leave = start.Choices[1];
        Assert.True(leave.OpensShop);
        Assert.Equal(DefinitionTestData.QuestId, leave.FinishesQuest);
        Assert.Null(leave.Next);
    }

    /// <summary>A quest definition preserves its prerequisites, objectives and rewards.</summary>
    [Fact]
    public void Quest_definition_preserves_values()
    {
        var definition = DefinitionTestData.CreateQuest();

        Assert.Equal(DefinitionTestData.QuestId, definition.Id);
        Assert.Equal("quest.wolves.name", definition.Name.Value);
        Assert.Equal("quest.wolves.description", definition.Description?.Value);
        Assert.Equal(3, definition.MinLevel);
        Assert.NotNull(definition.Requires);
        Assert.Equal(2, definition.Objectives.Length);
        Assert.Equal(new QuestObjective(DefinitionTestData.NpcId, null, 3), definition.Objectives[0]);
        Assert.Equal(new QuestObjective(null, DefinitionTestData.ItemId, 2), definition.Objectives[1]);
        Assert.Equal(75, definition.Experience);
        Assert.Equal(new ItemStackDefinition(DefinitionTestData.ItemId, 5), Assert.Single(definition.Rewards));
    }

    /// <summary>Omitted dialogue choices and quest collections normalize to empty arrays.</summary>
    [Fact]
    public void Dialogue_and_quest_collection_defaults_are_empty()
    {
        var dialogue = new DialogueDefinition
        {
            Id = DefinitionTestData.DialogueId,
            Name = new LocalizationKey("dialogue.empty.name"),
        };
        var quest = new QuestDefinition
        {
            Id = DefinitionTestData.QuestId,
            Name = new LocalizationKey("quest.empty.name"),
        };

        Assert.False(dialogue.Nodes.IsDefault);
        Assert.Empty(dialogue.Nodes);
        Assert.False(quest.Objectives.IsDefault);
        Assert.Empty(quest.Objectives);
        Assert.False(quest.Rewards.IsDefault);
        Assert.Empty(quest.Rewards);

        var node = new DialogueNode { Key = "k", Text = new LocalizationKey("dialogue.empty.text") };
        Assert.False(node.Choices.IsDefault);
        Assert.Empty(node.Choices);

        var normalized = DefinitionTestData.CreateDialogue() with
        {
            Nodes =
            [
                new DialogueNode
                {
                    Key = "k",
                    Text = new LocalizationKey("dialogue.empty.text"),
                    Choices = default,
                },
            ],
        };
        Assert.False(normalized.Nodes[0].Choices.IsDefault);
        Assert.Empty(normalized.Nodes[0].Choices);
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
        Assert.False(definition.Effects.IsDefault);
        Assert.Empty(definition.Effects);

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

    /// <summary>Every definition type is sealed so no mutable subclass can exist.</summary>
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
    public void Definitions_are_sealed(Type definitionType)
    {
        Assert.True(definitionType.IsSealed);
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

    /// <summary>Built-in effect records preserve their fields and discriminate by the JSON type name.</summary>
    [Fact]
    public void Effect_records_preserve_values()
    {
        var damage = new DamageEffect(10);
        var change = new ChangeVitalEffect(VitalKind.Hp, -10);

        Assert.Equal(10, damage.Amount);
        Assert.Equal(EffectTypes.Damage, damage.Type);
        Assert.Equal(VitalKind.Hp, change.Vital);
        Assert.Equal(-10, change.Amount);
        Assert.Equal(EffectTypes.ChangeVital, change.Type);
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
