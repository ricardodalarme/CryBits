using System.Collections.Immutable;
using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Localization;
using CryBits.Content.Maps;
using CryBits.Core.Ids;
using CryBits.Core.Math;

namespace CryBits.Content.Reading;

/// <summary>
/// Decodes the compiler's definitions section back into a <see cref="DefinitionSet"/>.
/// </summary>
/// <remarks>
/// <para>
/// The reader mirrors <c>ContentSectionWriters.WriteDefinitions</c> field for field. It validates every
/// enum value, identity, and collection length, so a section that only a different content model could
/// have produced is rejected instead of being coerced into a plausible value.
/// </para>
/// <para>
/// The empty identity is treated as a malformed definition rather than as a legal "no value": a
/// published catalog never contains one, and <see cref="DefinitionCatalog{T}"/> would reject it later
/// with a less precise failure.
/// </para>
/// </remarks>
internal static class DefinitionSectionReader
{
    private const uint DefinitionsMagic = 0x46454443; // "CDEF"

    /// <summary>Decodes the definitions section.</summary>
    /// <param name="payload">The uncompressed section payload.</param>
    /// <param name="effects">The effect registry that knows the effect kinds, or <see langword="null"/> for built-ins.</param>
    /// <returns>The decoded definition set.</returns>
    /// <exception cref="SectionDecodeException">The payload is not a supported canonical definitions section.</exception>
    internal static DefinitionSet Read(ReadOnlySpan<byte> payload, EffectRegistry? effects = null)
    {
        var registry = effects ?? EffectRegistry.BuiltIn;
        var reader = new SectionPayloadReader(payload);
        reader.ReadHeader(DefinitionsMagic, "definitions", 5);

        var classes = ReadClasses(ref reader);
        var items = ReadItems(ref reader, registry);
        var npcs = ReadNpcs(ref reader);
        var shops = ReadShops(ref reader);
        var tilesets = ReadTilesets(ref reader);
        var dialogues = ReadDialogues(ref reader);
        var quests = ReadQuests(ref reader);
        for (var i = 0; i < npcs.Length; i++)
        {
            if (ReadOptionalId<DialogueDefinition>(ref reader) is { } conversation)
            {
                npcs = npcs.SetItem(i, npcs[i] with { Conversation = conversation });
            }
        }

        reader.EnsureEnd();

        try
        {
            return new DefinitionSet(
                new DefinitionCatalog<ClassDefinition>(classes),
                new DefinitionCatalog<ItemDefinition>(items),
                new DefinitionCatalog<NpcDefinition>(npcs),
                new DefinitionCatalog<ShopDefinition>(shops),
                new DefinitionCatalog<TilesetDefinition>(tilesets))
                .With(new DefinitionCatalog<DialogueDefinition>(dialogues))
                .With(new DefinitionCatalog<QuestDefinition>(quests));
        }
        catch (ArgumentException exception)
        {
            throw new SectionDecodeException(exception.Message, payload.Length);
        }
    }

    private static ImmutableArray<ClassDefinition> ReadClasses(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 16);
        var builder = ImmutableArray.CreateBuilder<ClassDefinition>(checked((int)count));

        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var sprite = new AssetId(reader.ReadGuid());
            var hasFemaleSprite = reader.ReadBool();
            var femaleSpriteId = reader.ReadGuid();
            var femaleSprite = hasFemaleSprite ? new AssetId(femaleSpriteId) : (AssetId?)null;
            var genders = (Gender)reader.ReadUInt16();
            if (genders == 0 || (genders & ~Gender.Unisex) != 0)
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant($"The class gender mask {(ushort)genders} is not defined."),
                    reader.Offset);
            }

            var stats = ReadStats(ref reader);
            var vitals = ReadVitals(ref reader);

            var itemCount = reader.ReadUInt32();
            reader.EnsureCount(itemCount, 20);
            var startingItems = ImmutableArray.CreateBuilder<ItemStackDefinition>(checked((int)itemCount));
            for (var item = 0; item < itemCount; item++)
            {
                startingItems.Add(
                    new ItemStackDefinition(new ContentId<ItemDefinition>(reader.ReadGuid()), reader.ReadInt32()));
            }

            var startMap = new MapId(reader.ReadGuid());
            var startPosition = new TilePosition(reader.ReadInt32(), reader.ReadInt32());
            var startDirection = ReadDirection(ref reader);
            var looks = ReadLooks(ref reader);

            builder.Add(
                new ClassDefinition
                {
                    Id = new ContentId<ClassDefinition>(RequireIdentity(id, "class")),
                    Name = name,
                    Description = description,
                    Sprite = sprite,
                    FemaleSprite = femaleSprite,
                    AllowedGenders = genders,
                    BaseStats = stats,
                    BaseVitals = vitals,
                    StartingItems = startingItems.MoveToImmutable(),
                    StartMap = startMap,
                    StartPosition = startPosition,
                    StartDirection = startDirection,
                    Looks = looks,
                });
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<LookDefinition> ReadLooks(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 16);
        var builder = ImmutableArray.CreateBuilder<LookDefinition>(checked((int)count));

        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var layers = ReadLookLayers(ref reader);
            builder.Add(
                new LookDefinition
                {
                    Id = new ContentId<LookDefinition>(RequireIdentity(id, "look")),
                    Name = name,
                    Description = description,
                    Layers = layers,
                });
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<LookLayer> ReadLookLayers(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 16);
        var builder = ImmutableArray.CreateBuilder<LookLayer>(checked((int)count));

        for (var i = 0; i < count; i++)
        {
            var rawRole = reader.ReadByte();
            if (!Enum.IsDefined((LookLayerRole)rawRole))
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant($"The look layer role {rawRole} is not defined."),
                    reader.Offset);
            }

            var sheet = new AssetId(reader.ReadGuid());
            LookTint? tint = null;
            if (reader.ReadBool())
            {
                tint = new LookTint(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte());
            }

            var order = reader.ReadInt32();
            var directionCount = reader.ReadUInt32();
            if (directionCount is not (0 or 4))
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant(
                        $"A look layer direction order must hold 0 or 4 entries, but it holds {directionCount}."),
                    reader.Offset);
            }

            var directionOrder = ImmutableArray<int>.Empty;
            if (directionCount == 4)
            {
                var orders = ImmutableArray.CreateBuilder<int>(4);
                for (var direction = 0; direction < 4; direction++)
                {
                    orders.Add(reader.ReadInt32());
                }

                directionOrder = orders.MoveToImmutable();
            }

            builder.Add(
                new LookLayer
                {
                    Role = (LookLayerRole)rawRole,
                    Sheet = sheet,
                    Tint = tint,
                    Order = order,
                    DirectionOrder = directionOrder,
                });
        }

        return builder.MoveToImmutable();
    }

    private static ItemAppearance? ReadItemAppearance(ref SectionPayloadReader reader)
    {
        if (!reader.ReadBool())
        {
            return null;
        }

        var addLayers = ReadLookLayers(ref reader);
        var hideCount = reader.ReadUInt32();
        reader.EnsureCount(hideCount, 1);
        var hideRoles = ImmutableArray.CreateBuilder<LookLayerRole>(checked((int)hideCount));
        for (var i = 0; i < hideCount; i++)
        {
            var rawRole = reader.ReadByte();
            if (!Enum.IsDefined((LookLayerRole)rawRole))
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant($"The hidden look layer role {rawRole} is not defined."),
                    reader.Offset);
            }

            hideRoles.Add((LookLayerRole)rawRole);
        }

        return new ItemAppearance
        {
            AddLayers = addLayers,
            HideRoles = hideRoles.MoveToImmutable(),
        };
    }

    private static ImmutableArray<ItemDefinition> ReadItems(ref SectionPayloadReader reader, EffectRegistry registry)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 24);
        var builder = ImmutableArray.CreateBuilder<ItemDefinition>(checked((int)count));

        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var icon = new AssetId(reader.ReadGuid());
            var rawKind = reader.ReadUInt16();
            var kind = ReadEnumValue<ItemKind>(rawKind, "item kind", reader.Offset);
            var stackable = reader.ReadBool();
            var maxStack = reader.ReadInt32();
            var equipped = reader.ReadUInt16();
            if (equipped != 0 && !Enum.IsDefined(typeof(EquipmentSlot), (int)(equipped - 1)))
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant($"The item equipment slot {equipped} is not defined."),
                    reader.Offset);
            }

            var hasRequiredClass = reader.ReadBool();
            var requiredClassId = reader.ReadGuid();
            var requiredClass = hasRequiredClass
                ? new ContentId<ClassDefinition>(RequireIdentity(requiredClassId, "required class"))
                : (ContentId<ClassDefinition>?)null;
            var price = reader.ReadInt32();
            var potionExperience = checked((long)reader.ReadUInt64());

            var modifierCount = reader.ReadUInt32();
            reader.EnsureCount(modifierCount, 5);
            var modifiers = ImmutableArray.CreateBuilder<AttributeModifier>(checked((int)modifierCount));
            for (var modifier = 0; modifier < modifierCount; modifier++)
            {
                var attribute = reader.ReadByte();
                if (!Enum.IsDefined(typeof(AttributeKind), (int)attribute))
                {
                    throw new SectionDecodeException(
                        FormattableString.Invariant($"The attribute kind {attribute} is not defined."),
                        reader.Offset);
                }

                modifiers.Add(new AttributeModifier((AttributeKind)attribute, reader.ReadInt32()));
            }

            var effectCount = reader.ReadUInt32();
            reader.EnsureCount(effectCount, 3);
            var effects = ImmutableArray.CreateBuilder<Effect>(checked((int)effectCount));
            for (var effect = 0; effect < effectCount; effect++)
            {
                effects.Add(ReadEffect(ref reader, registry));
            }

            var appearance = ReadItemAppearance(ref reader);

            builder.Add(
                new ItemDefinition
                {
                    Id = new ContentId<ItemDefinition>(RequireIdentity(id, "item")),
                    Name = name,
                    Description = description,
                    Icon = icon,
                    Kind = kind,
                    Stackable = stackable,
                    MaxStack = maxStack,
                    EquipSlot = equipped == 0 ? null : (EquipmentSlot)(equipped - 1),
                    RequiredClass = requiredClass,
                    Price = price,
                    PotionExperience = potionExperience,
                    Modifiers = modifiers.MoveToImmutable(),
                    Effects = effects.MoveToImmutable(),
                    Appearance = appearance,
                });
        }

        return builder.MoveToImmutable();
    }

    private static Effect ReadEffect(ref SectionPayloadReader reader, EffectRegistry registry)
    {
        var offset = reader.Offset;
        var typeName = reader.ReadString();
        if (!registry.TryGetType(typeName, out var effectType))
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"The effect type '{typeName}' is not registered."),
                offset);
        }

        if (effectType == typeof(DamageEffect))
        {
            var amount = reader.ReadInt32();
            RequirePositive(amount, "damage amount", reader.Offset);
            return new DamageEffect(amount);
        }

        if (effectType == typeof(HealEffect))
        {
            var amount = reader.ReadInt32();
            RequirePositive(amount, "heal amount", reader.Offset);
            return new HealEffect(amount);
        }

        if (effectType == typeof(ChangeVitalEffect))
        {
            var vitalOffset = reader.Offset;
            var vital = reader.ReadByte();
            if (!Enum.IsDefined(typeof(VitalKind), (int)vital))
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant($"The change vital kind {vital} is not defined."),
                    vitalOffset);
            }

            var amount = reader.ReadInt32();
            if (amount == 0)
            {
                throw new SectionDecodeException("A change vital effect amount must not be zero.", reader.Offset);
            }

            return new ChangeVitalEffect((VitalKind)vital, amount);
        }

        if (effectType == typeof(GiveItemEffect))
        {
            var itemOffset = reader.Offset;
            var item = RequireNonEmptyGuid(reader.ReadGuid(), "give item", itemOffset);
            var amount = reader.ReadInt32();
            RequirePositive(amount, "give item amount", reader.Offset);
            return new GiveItemEffect(new ContentId<ItemDefinition>(item), amount);
        }

        if (effectType == typeof(TakeItemEffect))
        {
            var itemOffset = reader.Offset;
            var item = RequireNonEmptyGuid(reader.ReadGuid(), "take item", itemOffset);
            var amount = reader.ReadInt32();
            RequirePositive(amount, "take item amount", reader.Offset);
            return new TakeItemEffect(new ContentId<ItemDefinition>(item), amount);
        }

        if (effectType == typeof(GiveExperienceEffect))
        {
            var offsetAfter = reader.Offset;
            var raw = reader.ReadUInt64();
            if (raw is 0 or > long.MaxValue)
            {
                throw new SectionDecodeException(
                    "A give experience amount must be between 1 and the signed 64-bit maximum.",
                    offsetAfter);
            }

            return new GiveExperienceEffect(checked((long)raw));
        }

        if (effectType == typeof(WarpEffect))
        {
            var mapOffset = reader.Offset;
            var map = RequireNonEmptyGuid(reader.ReadGuid(), "warp map", mapOffset);
            var x = reader.ReadInt32();
            var y = reader.ReadInt32();
            return new WarpEffect(new MapId(map), new TilePosition(x, y));
        }

        if (effectType == typeof(ApplyStatusEffect))
        {
            var status = reader.ReadString();
            if (string.IsNullOrWhiteSpace(status))
            {
                throw new SectionDecodeException("An apply status effect needs a non-empty status name.", reader.Offset);
            }

            var duration = reader.ReadInt32();
            RequirePositive(duration, "apply status duration", reader.Offset);
            return new ApplyStatusEffect(status, duration);
        }

        if (effectType == typeof(RemoveStatusEffect))
        {
            var status = reader.ReadString();
            if (string.IsNullOrWhiteSpace(status))
            {
                throw new SectionDecodeException("A remove status effect needs a non-empty status name.", reader.Offset);
            }

            return new RemoveStatusEffect(status);
        }

        if (registry.TryGetCodec(effectType, out var codec))
        {
            var fields = ReadEffectFields(ref reader);
            try
            {
                return codec.ReadFields(fields);
            }
            catch (FormatException exception)
            {
                throw new SectionDecodeException(exception.Message, offset);
            }
        }

        throw new SectionDecodeException(
            FormattableString.Invariant($"The effect type '{typeName}' has no bundle reader."),
            offset);
    }

    private static EffectFields ReadEffectFields(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 4);
        var fields = new List<EffectField>(checked((int)count));
        for (var index = 0; index < count; index++)
        {
            var name = reader.ReadString();
            var kind = (EffectFieldKind)reader.ReadByte();
            EffectValue value;
            switch (kind)
            {
                case EffectFieldKind.Integer:
                    value = EffectValue.FromInteger(unchecked((long)reader.ReadUInt64()));
                    break;

                case EffectFieldKind.Boolean:
                    value = EffectValue.FromBoolean(reader.ReadBool());
                    break;

                case EffectFieldKind.Text:
                    value = EffectValue.FromText(reader.ReadString());
                    break;

                case EffectFieldKind.Guid:
                    value = EffectValue.FromGuid(reader.ReadGuid());
                    break;

                default:
                    throw new SectionDecodeException(
                        FormattableString.Invariant($"The effect field kind {(byte)kind} is not defined."),
                        reader.Offset);
            }

            fields.Add(new EffectField(name, value));
        }

        try
        {
            return EffectFieldsBuilder.From(fields);
        }
        catch (FormatException exception)
        {
            throw new SectionDecodeException(exception.Message, reader.Offset);
        }
    }

    private static void RequirePositive(int value, string field, int offset)
    {
        if (value <= 0)
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"The {field} must be positive, but it is {value}."),
                offset);
        }
    }

    private static Guid RequireNonEmptyGuid(Guid value, string field, int offset)
    {
        if (value == Guid.Empty)
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"The {field} identity is empty."),
                offset);
        }

        return value;
    }

    private static ImmutableArray<NpcDefinition> ReadNpcs(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 24);
        var builder = ImmutableArray.CreateBuilder<NpcDefinition>(checked((int)count));

        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var sprite = new AssetId(reader.ReadGuid());
            var rawBehavior = reader.ReadUInt16();
            var behavior = ReadEnumValue<NpcBehavior>(rawBehavior, "npc behavior", reader.Offset);
            var stats = ReadStats(ref reader);
            var vitals = ReadVitals(ref reader);
            var aggroRange = reader.ReadInt32();
            var movementSpeed = reader.ReadInt32();
            var experience = checked((long)reader.ReadUInt64());

            var dropCount = reader.ReadUInt32();
            reader.EnsureCount(dropCount, 28);
            var drops = ImmutableArray.CreateBuilder<LootEntry>(checked((int)dropCount));
            for (var drop = 0; drop < dropCount; drop++)
            {
                drops.Add(
                    new LootEntry(
                        new ContentId<ItemDefinition>(RequireIdentity(reader.ReadGuid(), "loot item")),
                        reader.ReadInt32(),
                        reader.ReadInt32(),
                        reader.ReadInt32()));
            }

            var dialogue = ReadOptionalString(ref reader);
            var hasShop = reader.ReadBool();
            var shopId = reader.ReadGuid();
            var shop = hasShop
                ? new ContentId<ShopDefinition>(RequireIdentity(shopId, "npc shop"))
                : (ContentId<ShopDefinition>?)null;
            var respawnSeconds = reader.ReadInt32();

            builder.Add(
                new NpcDefinition
                {
                    Id = new ContentId<NpcDefinition>(RequireIdentity(id, "npc")),
                    Name = name,
                    Description = description,
                    Sprite = sprite,
                    Behavior = behavior,
                    Stats = stats,
                    Vitals = vitals,
                    AggroRangeTiles = aggroRange,
                    MovementSpeed = movementSpeed,
                    ExperienceReward = experience,
                    Drops = drops.MoveToImmutable(),
                    Dialogue = dialogue,
                    Shop = shop,
                    RespawnSeconds = respawnSeconds,
                });
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<ShopDefinition> ReadShops(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 16);
        var builder = ImmutableArray.CreateBuilder<ShopDefinition>(checked((int)count));

        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var itemCount = reader.ReadUInt32();
            reader.EnsureCount(itemCount, 24);
            var items = ImmutableArray.CreateBuilder<ShopItem>(checked((int)itemCount));
            for (var item = 0; item < itemCount; item++)
            {
                items.Add(
                    new ShopItem(
                        new ContentId<ItemDefinition>(RequireIdentity(reader.ReadGuid(), "shop item")),
                        reader.ReadInt32(),
                        reader.ReadInt32()));
            }

            builder.Add(
                new ShopDefinition
                {
                    Id = new ContentId<ShopDefinition>(RequireIdentity(id, "shop")),
                    Name = name,
                    Description = description,
                    Items = items.MoveToImmutable(),
                });
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<TilesetDefinition> ReadTilesets(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 16);
        var builder = ImmutableArray.CreateBuilder<TilesetDefinition>(checked((int)count));

        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var texture = new AssetId(reader.ReadGuid());
            var tileWidth = reader.ReadInt32();
            var tileHeight = reader.ReadInt32();

            var tileCount = reader.ReadUInt32();
            reader.EnsureCount(tileCount, 22);
            var tiles = ImmutableArray.CreateBuilder<TilesetTile>(checked((int)tileCount));
            for (var tile = 0; tile < tileCount; tile++)
            {
                var index = reader.ReadInt32();
                var sourceX = reader.ReadInt32();
                var sourceY = reader.ReadInt32();
                var width = reader.ReadInt32();
                var height = reader.ReadInt32();
                var blocked = reader.ReadBool();
                var rawFlags = reader.ReadByte();
                if ((rawFlags & ~DefinedTileFlags) != 0)
                {
                    throw new SectionDecodeException(
                        FormattableString.Invariant($"The tileset tile flag value {rawFlags} is not defined."),
                        reader.Offset);
                }

                tiles.Add(new TilesetTile(index, sourceX, sourceY, width, height, blocked, (TileFlags)rawFlags));
            }

            var autotileCount = reader.ReadUInt32();
            reader.EnsureCount(autotileCount, 9);
            var autotiles = ImmutableArray.CreateBuilder<AutotileDefinition>(checked((int)autotileCount));
            for (var autotile = 0; autotile < autotileCount; autotile++)
            {
                var autotileName = reader.ReadString();
                var rawLayout = reader.ReadByte();
                if (!Enum.IsDefined((AutotileLayout)rawLayout))
                {
                    throw new SectionDecodeException(
                        FormattableString.Invariant($"The autotile layout value {rawLayout} is not defined."),
                        reader.Offset);
                }

                var layout = (AutotileLayout)rawLayout;
                var autotileTileCount = reader.ReadUInt32();
                reader.EnsureCount(autotileTileCount, sizeof(int));
                var autotileTiles = ImmutableArray.CreateBuilder<int>(checked((int)autotileTileCount));
                for (var tile = 0; tile < autotileTileCount; tile++)
                {
                    autotileTiles.Add(reader.ReadInt32());
                }

                if (autotileTileCount != AutotileRules.TileCount(layout))
                {
                    throw new SectionDecodeException(
                        FormattableString.Invariant(
                            $"The {layout} autotile needs {AutotileRules.TileCount(layout)} tiles, but it declares {autotileTileCount}."),
                        reader.Offset);
                }

                autotiles.Add(
                    new AutotileDefinition
                    {
                        Name = autotileName,
                        Layout = layout,
                        Tiles = autotileTiles.MoveToImmutable(),
                    });
            }

            builder.Add(
                new TilesetDefinition
                {
                    Id = new ContentId<TilesetDefinition>(RequireIdentity(id, "tileset")),
                    Name = name,
                    Description = description,
                    Texture = texture,
                    TileWidth = tileWidth,
                    TileHeight = tileHeight,
                    Tiles = tiles.MoveToImmutable(),
                    Autotiles = autotiles.MoveToImmutable(),
                });
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<DialogueDefinition> ReadDialogues(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 16);
        var builder = ImmutableArray.CreateBuilder<DialogueDefinition>(checked((int)count));

        for (var i = 0; i < count; i++)
        {
            var id = reader.ReadGuid();
            var nodeCount = reader.ReadUInt32();
            reader.EnsureCount(nodeCount, 8);
            var nodes = ImmutableArray.CreateBuilder<DialogueNode>(checked((int)nodeCount));
            for (var n = 0; n < nodeCount; n++)
            {
                var key = reader.ReadString();
                var text = new LocalizationKey(reader.ReadString());
                var when = ReadCondition(ref reader);
                var choiceCount = reader.ReadUInt32();
                reader.EnsureCount(choiceCount, 8);
                var choices = ImmutableArray.CreateBuilder<DialogueChoice>(checked((int)choiceCount));
                for (var c = 0; c < choiceCount; c++)
                {
                    var choiceText = new LocalizationKey(reader.ReadString());
                    var choiceWhen = ReadCondition(ref reader);
                    var hasNext = reader.ReadBool();
                    var next = reader.ReadString();
                    choices.Add(new DialogueChoice
                    {
                        Text = choiceText,
                        When = choiceWhen,
                        Next = hasNext ? next : null,
                        OpensShop = reader.ReadBool(),
                        StartsQuest = ReadOptionalId<QuestDefinition>(ref reader),
                        FinishesQuest = ReadOptionalId<QuestDefinition>(ref reader),
                    });
                }

                nodes.Add(new DialogueNode { Key = key, Text = text, When = when, Choices = choices.MoveToImmutable() });
            }

            builder.Add(new DialogueDefinition
            {
                Id = new ContentId<DialogueDefinition>(RequireIdentity(id, "dialogue")),
                Name = LocalizationKey.Empty,
                Nodes = nodes.MoveToImmutable(),
            });
        }

        return builder.MoveToImmutable();
    }

    private static DialogueCondition ReadCondition(ref SectionPayloadReader reader)
    {
        var quest = ReadOptionalId<QuestDefinition>(ref reader);
        var state = ReadEnumValue<QuestState>(reader.ReadByte(), "quest state", reader.Offset);
        return new DialogueCondition(quest, state, reader.ReadInt32());
    }

    private static ContentId<T>? ReadOptionalId<T>(ref SectionPayloadReader reader)
        where T : Definition<T>
    {
        var present = reader.ReadBool();
        var value = reader.ReadGuid();
        return present ? new ContentId<T>(RequireIdentity(value, "reference")) : null;
    }

    private static ImmutableArray<QuestDefinition> ReadQuests(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 16);
        var builder = ImmutableArray.CreateBuilder<QuestDefinition>(checked((int)count));

        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var minLevel = reader.ReadInt32();
            var requires = ReadOptionalId<QuestDefinition>(ref reader);
            var objectiveCount = reader.ReadUInt32();
            reader.EnsureCount(objectiveCount, 8);
            var objectives = ImmutableArray.CreateBuilder<QuestObjective>(checked((int)objectiveCount));
            for (var o = 0; o < objectiveCount; o++)
            {
                objectives.Add(new QuestObjective(
                    ReadOptionalId<NpcDefinition>(ref reader),
                    ReadOptionalId<ItemDefinition>(ref reader),
                    reader.ReadInt32()));
            }

            var experience = reader.ReadInt32();
            var rewardCount = reader.ReadUInt32();
            reader.EnsureCount(rewardCount, 20);
            var rewards = ImmutableArray.CreateBuilder<ItemStackDefinition>(checked((int)rewardCount));
            for (var r = 0; r < rewardCount; r++)
            {
                rewards.Add(new ItemStackDefinition(
                    new ContentId<ItemDefinition>(RequireIdentity(reader.ReadGuid(), "quest reward")),
                    reader.ReadInt32()));
            }

            builder.Add(new QuestDefinition
            {
                Id = new ContentId<QuestDefinition>(RequireIdentity(id, "quest")),
                Name = name,
                Description = description,
                MinLevel = minLevel,
                Requires = requires,
                Objectives = objectives.MoveToImmutable(),
                Experience = experience,
                Rewards = rewards.MoveToImmutable(),
            });
        }

        return builder.MoveToImmutable();
    }

    private static readonly byte DefinedTileFlags = SectionEnums.DefinedByteFlags<TileFlags>();

    private static (Guid Id, LocalizationKey Name, LocalizationKey? Description) ReadCommon(
        ref SectionPayloadReader reader)
    {
        var id = reader.ReadGuid();
        var name = new LocalizationKey(reader.ReadString());
        var description = ReadOptionalString(ref reader);
        return (id, name, description);
    }

    private static LocalizationKey? ReadOptionalString(ref SectionPayloadReader reader) =>
        reader.ReadBool() ? new LocalizationKey(reader.ReadString()) : null;

    private static StatBlock ReadStats(ref SectionPayloadReader reader) =>
        new(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());

    private static Vitals ReadVitals(ref SectionPayloadReader reader) =>
        new(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());

    private static Direction ReadDirection(ref SectionPayloadReader reader)
    {
        var raw = reader.ReadByte();
        if (!Enum.IsDefined(typeof(Direction), (int)raw))
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"The direction value {raw} is not defined."),
                reader.Offset);
        }

        return (Direction)raw;
    }

    private static TEnum ReadEnumValue<TEnum>(ushort raw, string name, int offset)
        where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(typeof(TEnum), (int)raw))
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"The {name} value {raw} is not defined."),
                offset);
        }

        return (TEnum)Enum.ToObject(typeof(TEnum), raw);
    }

    private static Guid RequireIdentity(Guid value, string kind)
    {
        if (value == Guid.Empty)
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"A {kind} definition carries an empty identity."),
                0);
        }

        return value;
    }
}
