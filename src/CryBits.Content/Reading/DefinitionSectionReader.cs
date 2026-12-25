using CryBits.Content.Assets;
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
        reader.ReadHeader(DefinitionsMagic, "definitions", 8);

        var classes = ReadClasses(ref reader, registry);
        var items = ReadItems(ref reader, registry);
        var npcs = ReadNpcs(ref reader);
        var shops = ReadShops(ref reader);
        var tilesets = ReadTilesets(ref reader);
        var dialogues = ReadDialogues(ref reader, registry);
        var quests = ReadQuests(ref reader);
        for (var i = 0; i < npcs.Length; i++)
        {
            if (ReadOptionalId<DialogueDefinition>(ref reader) is { } conversation)
            {
                npcs = npcs.SetItem(i, npcs[i] with { Conversation = conversation });
            }
        }

        var stats = ReadStatDefinitions(ref reader);
        var vitals = ReadVitalDefinitions(ref reader);
        var equipmentSlots = ReadEquipmentSlotDefinitions(ref reader);
        var itemCategories = ReadItemCategoryDefinitions(ref reader);
        var damageTypes = ReadDamageTypeDefinitions(ref reader);
        var rarities = ReadRarityDefinitions(ref reader);
        var weathers = ReadWeatherDefinitions(ref reader);
        var variables = ReadVariableDefinitions(ref reader);
        var statuses = ReadStatusDefinitions(ref reader, registry);
        var spells = ReadSpellDefinitions(ref reader, registry);
        var lootTables = ReadLootTables(ref reader);
        var events = ReadEventDefinitions(ref reader, registry);
        var visualEffects = ReadVisualEffects(ref reader);

        reader.EnsureEnd();

        try
        {
            var definitions = new DefinitionSet(
                new DefinitionCatalog<ClassDefinition>(classes),
                new DefinitionCatalog<ItemDefinition>(items),
                new DefinitionCatalog<NpcDefinition>(npcs),
                new DefinitionCatalog<ShopDefinition>(shops),
                new DefinitionCatalog<TilesetDefinition>(tilesets))
            {
                Dialogues = new DefinitionCatalog<DialogueDefinition>(dialogues),
                Quests = new DefinitionCatalog<QuestDefinition>(quests),
            };
            return definitions with
            {
                Stats = new DefinitionCatalog<StatDefinition>(stats),
                Vitals = new DefinitionCatalog<VitalDefinition>(vitals),
                EquipmentSlots = new DefinitionCatalog<EquipmentSlotDefinition>(equipmentSlots),
                ItemCategories = new DefinitionCatalog<ItemCategoryDefinition>(itemCategories),
                DamageTypes = new DefinitionCatalog<DamageTypeDefinition>(damageTypes),
                Rarities = new DefinitionCatalog<RarityDefinition>(rarities),
                Weathers = new DefinitionCatalog<WeatherDefinition>(weathers),
                Variables = new DefinitionCatalog<VariableDefinition>(variables),
                Statuses = new DefinitionCatalog<StatusDefinition>(statuses),
                Spells = new DefinitionCatalog<SpellDefinition>(spells),
                LootTables = new DefinitionCatalog<LootTableDefinition>(lootTables),
                Events = new DefinitionCatalog<EventDefinition>(events),
                VisualEffects = new DefinitionCatalog<VisualEffectDefinition>(visualEffects),
            };
        }
        catch (ArgumentException exception)
        {
            throw new SectionDecodeException(exception.Message, payload.Length);
        }
    }

    private static ImmutableArray<ClassDefinition> ReadClasses(ref SectionPayloadReader reader, EffectRegistry registry)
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
            var resistances = ReadResistances(ref reader);
            var classModifiers = ReadAttributeModifiers(ref reader);
            var classStatModifiers = ReadStatModifiers(ref reader);
            var locked = reader.ReadBool();
            var parentClass = ReadOptionalId<ClassDefinition>(ref reader);
            var requiredLevel = reader.ReadInt32();
            var keepLevel = reader.ReadBool();
            var resetStats = reader.ReadBool();
            var hasStatPoints = reader.ReadBool();
            var statPointsValue = reader.ReadInt32();
            var experienceFormula = reader.ReadString();
            var tableCount = reader.ReadUInt32();
            reader.EnsureCount(tableCount, 8);
            var experienceTable = ImmutableArray.CreateBuilder<long>(checked((int)tableCount));
            for (var row = 0; row < tableCount; row++)
            {
                experienceTable.Add(checked((long)reader.ReadUInt64()));
            }

            var rewardCount = reader.ReadUInt32();
            reader.EnsureCount(rewardCount, 12);
            var rewards = ImmutableArray.CreateBuilder<LevelRewardDefinition>(checked((int)rewardCount));
            for (var reward = 0; reward < rewardCount; reward++)
            {
                var rewardLevel = reader.ReadInt32();
                var rewardPoints = reader.ReadInt32();
                rewards.Add(
                    new LevelRewardDefinition
                    {
                        Level = rewardLevel,
                        StatPoints = rewardPoints,
                        Effects = ReadEffectList(ref reader, registry),
                    });
            }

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
                    Resistances = resistances,
                    Modifiers = classModifiers,
                    StatModifiers = classStatModifiers,
                    Locked = locked,
                    ParentClass = parentClass,
                    RequiredLevel = requiredLevel,
                    KeepLevelOnChange = keepLevel,
                    ResetStatsOnChange = resetStats,
                    StatPointsPerLevel = hasStatPoints ? statPointsValue : null,
                    ExperienceFormula = experienceFormula.Length > 0 ? experienceFormula : null,
                    ExperienceTable = experienceTable.MoveToImmutable(),
                    LevelRewards = rewards.MoveToImmutable(),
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

            var heldAt = (AnchorPoint)reader.ReadByte();
            if (!Enum.IsDefined(heldAt))
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant($"The look layer anchor {(byte)heldAt} is not defined."),
                    reader.Offset);
            }

            builder.Add(
                new LookLayer
                {
                    HeldAt = heldAt,
                    Role = (LookLayerRole)rawRole,
                    Sheet = sheet,
                    Tint = tint,
                    Order = order,
                    DirectionOrder = directionOrder,
                });
        }

        return builder.MoveToImmutable();
    }

    private static WeaponProfile? ReadWeapon(ref SectionPayloadReader reader)
    {
        if (!reader.ReadBool())
        {
            return null;
        }

        var shape = reader.ReadByte();
        if (!Enum.IsDefined((WeaponShape)shape))
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"The weapon shape {shape} is not defined."),
                reader.Offset);
        }

        return new WeaponProfile
        {
            Shape = (WeaponShape)shape,
            RangeTiles = reader.ReadInt32(),
            AttackTicks = reader.ReadInt32(),
            MaxTargets = reader.ReadInt32(),
            DamagePercent = reader.ReadInt32(),
            ProjectileSpeed = reader.ReadInt32(),
            ProjectileSprite = new AssetId(reader.ReadGuid()),
            SwingSound = new AssetId(reader.ReadGuid()),
            SwingVisual = ReadOptionalId<VisualEffectDefinition>(ref reader),
            ProjectileVisual = ReadOptionalId<VisualEffectDefinition>(ref reader),
            ImpactVisual = ReadOptionalId<VisualEffectDefinition>(ref reader),
        };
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

            var modifiers = ReadAttributeModifiers(ref reader);

            var effectCount = reader.ReadUInt32();
            reader.EnsureCount(effectCount, 3);
            var effects = ImmutableArray.CreateBuilder<Effect>(checked((int)effectCount));
            for (var effect = 0; effect < effectCount; effect++)
            {
                effects.Add(ReadEffect(ref reader, registry));
            }

            var appearance = ReadItemAppearance(ref reader);
            var equipSlotId = ReadOptionalId<EquipmentSlotDefinition>(ref reader);
            var category = ReadOptionalId<ItemCategoryDefinition>(ref reader);
            var rarity = ReadOptionalId<RarityDefinition>(ref reader);
            var damageType = ReadOptionalId<DamageTypeDefinition>(ref reader);
            var statModifiers = ReadStatModifiers(ref reader);
            var itemResistances = ReadResistances(ref reader);
            var useConditions = ReadConditionList(ref reader);
            var weapon = ReadWeapon(ref reader);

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
                    Modifiers = modifiers,
                    Effects = effects.MoveToImmutable(),
                    UseConditions = useConditions,
                    Appearance = appearance,
                    Weapon = weapon,
                    EquipSlotId = equipSlotId,
                    Category = category,
                    Rarity = rarity,
                    DamageType = damageType,
                    StatModifiers = statModifiers,
                    Resistances = itemResistances,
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

        var effect = ReadEffectBody(ref reader, registry, effectType, typeName, offset);
        var target = ReadEnumValue<EffectTarget>(reader.ReadByte(), "effect target", reader.Offset);
        var areaRadiusTiles = reader.ReadInt32();
        var chancePercent = reader.ReadInt32();
        var hasFormula = reader.ReadBool();
        var amountFormula = hasFormula ? reader.ReadString() : null;
        var conditions = ReadConditionList(ref reader);
        var delayTicks = reader.ReadInt32();
        var repeatCount = reader.ReadInt32();
        var repeatIntervalTicks = reader.ReadInt32();

        if (!hasFormula)
        {
            if (effect is DamageEffect dmg)
            {
                RequirePositive(dmg.Amount, "damage amount", reader.Offset);
            }
            else if (effect is HealEffect heal)
            {
                RequirePositive(heal.Amount, "heal amount", reader.Offset);
            }
            else if (effect is ChangeVitalEffect cv && cv.Amount == 0)
            {
                throw new SectionDecodeException("A change vital effect amount must not be zero.", reader.Offset);
            }
        }

        return effect with
        {
            Target = target,
            AreaRadiusTiles = areaRadiusTiles,
            ChancePercent = chancePercent,
            AmountFormula = amountFormula,
            Conditions = conditions,
            DelayTicks = delayTicks,
            RepeatCount = repeatCount,
            RepeatIntervalTicks = repeatIntervalTicks,
        };
    }

    private static Effect ReadEffectBody(
        ref SectionPayloadReader reader,
        EffectRegistry registry,
        Type effectType,
        string typeName,
        int offset)
    {
        if (effectType == typeof(DamageEffect))
        {
            var amount = reader.ReadInt32();
            return new DamageEffect(amount) { DamageType = ReadOptionalId<DamageTypeDefinition>(ref reader) };
        }

        if (effectType == typeof(HealEffect))
        {
            var amount = reader.ReadInt32();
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

        if (effectType == typeof(SetRespawnEffect))
        {
            var mapOffset = reader.Offset;
            var map = RequireNonEmptyGuid(reader.ReadGuid(), "respawn map", mapOffset);
            var x = reader.ReadInt32();
            var y = reader.ReadInt32();
            return new SetRespawnEffect(new MapId(map), new TilePosition(x, y));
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
            var category = ReadEnumValue<StatusCategory>(reader.ReadByte(), "remove status category", reader.Offset);
            if (string.IsNullOrWhiteSpace(status) && category == StatusCategory.None)
            {
                throw new SectionDecodeException(
                    "A remove status effect needs a non-empty status name or a status category.",
                    reader.Offset);
            }

            return new RemoveStatusEffect(status, category);
        }

        if (effectType == typeof(LearnSpellEffect))
        {
            var spell = reader.ReadString();
            return SpellDefinition.IsValidKey(spell)
                ? new LearnSpellEffect(spell)
                : throw new SectionDecodeException("A learn spell effect needs a spell key.", reader.Offset);
        }

        if (effectType == typeof(DashEffect))
        {
            var tiles = reader.ReadInt32();
            RequirePositive(tiles, "dash tiles", reader.Offset);
            return new DashEffect(tiles);
        }

        if (effectType == typeof(SetVariableEffect))
        {
            var key = reader.ReadString();
            var scope = ReadEnumValue<VariableScope>(reader.ReadByte(), "variable scope", reader.Offset);
            var op = ReadEnumValue<VariableOperation>(reader.ReadByte(), "variable operation", reader.Offset);
            var value = unchecked((long)reader.ReadUInt64());
            var maxValue = unchecked((long)reader.ReadUInt64());
            return new SetVariableEffect(key, scope, op, value, maxValue);
        }

        if (effectType == typeof(FullRestoreEffect))
        {
            return new FullRestoreEffect();
        }

        if (effectType == typeof(DrainEffect))
        {
            var amount = reader.ReadInt32();
            var healPercent = reader.ReadInt32();
            return new DrainEffect(amount, healPercent);
        }

        if (effectType == typeof(ReviveEffect))
        {
            var hpPercent = reader.ReadInt32();
            return new ReviveEffect(hpPercent);
        }

        if (effectType == typeof(GiveStatPointsEffect))
        {
            var amount = reader.ReadInt32();
            RequirePositive(amount, "stat points amount", reader.Offset);
            return new GiveStatPointsEffect(amount);
        }

        if (effectType == typeof(ChangeClassEffect))
        {
            var classId = reader.ReadGuid();
            return new ChangeClassEffect(new ContentId<ClassDefinition>(RequireIdentity(classId, "change class target")));
        }

        if (effectType == typeof(PlayVisualEffect))
        {
            return new PlayVisualEffect(new ContentId<VisualEffectDefinition>(RequireIdentity(reader.ReadGuid(), "visual effect")));
        }

        if (effectType == typeof(ResetStatsEffect))
        {
            return new ResetStatsEffect();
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
            var appears = reader.ReadInt32();
            if (appears is < 0 or > (int)NpcPresence.ByNight)
            {
                throw new SectionDecodeException("An NPC presence is unknown.", reader.Offset);
            }

            var npcResistances = ReadResistances(ref reader);
            var npcLevel = reader.ReadInt32();
            var spellCount = reader.ReadUInt32();
            reader.EnsureCount(spellCount, 16);
            var npcSpells = ImmutableArray.CreateBuilder<ContentId<SpellDefinition>>(checked((int)spellCount));
            for (var spell = 0; spell < spellCount; spell++)
            {
                npcSpells.Add(new ContentId<SpellDefinition>(RequireIdentity(reader.ReadGuid(), "npc spell")));
            }

            var tableCount = reader.ReadUInt32();
            reader.EnsureCount(tableCount, 16);
            var npcTables = ImmutableArray.CreateBuilder<ContentId<LootTableDefinition>>(checked((int)tableCount));
            for (var table = 0; table < tableCount; table++)
            {
                npcTables.Add(new ContentId<LootTableDefinition>(RequireIdentity(reader.ReadGuid(), "npc loot table")));
            }

            var title = ReadOptionalString(ref reader);
            var tint = new LookTint(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte());
            var unattackable = reader.ReadBool();
            var boss = reader.ReadBool();
            var lootEveryKill = reader.ReadBool();
            var faction = reader.ReadString();
            var enemyCount = reader.ReadUInt32();
            reader.EnsureCount(enemyCount, 4);
            var enemies = ImmutableArray.CreateBuilder<string>(checked((int)enemyCount));
            for (var j = 0; j < enemyCount; j++)
            {
                enemies.Add(reader.ReadString());
            }

            var npcWeapon = ReadWeapon(ref reader);
            var hasRare = reader.ReadBool();
            var rareId = reader.ReadGuid();
            var rareChance = reader.ReadInt32();
            var leash = reader.ReadInt32();
            var npcRules = ReadRules(ref reader);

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
                    LootTables = npcTables.MoveToImmutable(),
                    Title = title,
                    Tint = tint,
                    Unattackable = unattackable,
                    Boss = boss,
                    LootEveryKill = lootEveryKill,
                    Faction = faction,
                    Enemies = enemies.MoveToImmutable(),
                    Weapon = npcWeapon,
                    RareVersion = hasRare ? new ContentId<NpcDefinition>(RequireIdentity(rareId, "npc rare version")) : null,
                    RareChancePerMille = rareChance,
                    LeashTiles = leash,
                    Rules = npcRules,
                    Dialogue = dialogue,
                    Shop = shop,
                    RespawnSeconds = respawnSeconds,
                    Appears = (NpcPresence)appears,
                    Resistances = npcResistances,
                    Level = npcLevel,
                    Spells = npcSpells.MoveToImmutable(),
                });
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<BehaviorRule> ReadRules(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 15);
        var rules = ImmutableArray.CreateBuilder<BehaviorRule>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            var when = ReadEnumValue<BehaviorWhen>(reader.ReadByte(), "behaviour condition", reader.Offset);
            var value = reader.ReadInt32();
            var does = ReadEnumValue<BehaviorDo>(reader.ReadByte(), "behaviour action", reader.Offset);
            var amount = reader.ReadInt32();
            var hasSpell = reader.ReadBool();
            var spell = reader.ReadGuid();
            var hasNpc = reader.ReadBool();
            var npc = reader.ReadGuid();
            var text = new LocalizationKey(reader.ReadString());
            rules.Add(new BehaviorRule
            {
                When = when,
                Value = value,
                Do = does,
                Amount = amount,
                Spell = hasSpell ? new ContentId<SpellDefinition>(RequireIdentity(spell, "behaviour spell")) : null,
                Npc = hasNpc ? new ContentId<NpcDefinition>(RequireIdentity(npc, "behaviour helper")) : null,
                Text = text,
                CooldownSeconds = reader.ReadInt32(),
            });
        }

        return rules.MoveToImmutable();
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

            var openHour = reader.ReadInt32();
            var closeHour = reader.ReadInt32();
            var entryConditions = ReadConditionList(ref reader);
            var buyConditions = ReadConditionList(ref reader);

            builder.Add(
                new ShopDefinition
                {
                    Id = new ContentId<ShopDefinition>(RequireIdentity(id, "shop")),
                    Name = name,
                    Description = description,
                    Items = items.MoveToImmutable(),
                    OpenHour = openHour,
                    CloseHour = closeHour,
                    EntryConditions = entryConditions,
                    BuyConditions = buyConditions,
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

    private static ImmutableArray<DialogueDefinition> ReadDialogues(ref SectionPayloadReader reader, EffectRegistry registry)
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
                var nodeConditions = ReadConditionList(ref reader);
                var choiceCount = reader.ReadUInt32();
                reader.EnsureCount(choiceCount, 8);
                var choices = ImmutableArray.CreateBuilder<DialogueChoice>(checked((int)choiceCount));
                for (var c = 0; c < choiceCount; c++)
                {
                    var choiceText = new LocalizationKey(reader.ReadString());
                    var choiceWhen = ReadCondition(ref reader);
                    var choiceConditions = ReadConditionList(ref reader);
                    var choiceEffectCount = reader.ReadUInt32();
                    reader.EnsureCount(choiceEffectCount, 1);
                    var choiceEffects = ImmutableArray.CreateBuilder<Effect>(checked((int)choiceEffectCount));
                    for (var e = 0; e < choiceEffectCount; e++)
                    {
                        choiceEffects.Add(ReadEffect(ref reader, registry));
                    }

                    var hasNext = reader.ReadBool();
                    var next = reader.ReadString();
                    choices.Add(new DialogueChoice
                    {
                        Text = choiceText,
                        When = choiceWhen,
                        Conditions = choiceConditions,
                        Effects = choiceEffects.MoveToImmutable(),
                        Next = hasNext ? next : null,
                        OpensShop = reader.ReadBool(),
                        StartsQuest = ReadOptionalId<QuestDefinition>(ref reader),
                        FinishesQuest = ReadOptionalId<QuestDefinition>(ref reader),
                        LockedText = reader.ReadString() is { Length: > 0 } locked ? new LocalizationKey(locked) : LocalizationKey.Empty,
                    });
                }

                nodes.Add(new DialogueNode
                {
                    Key = key,
                    Text = text,
                    When = when,
                    Conditions = nodeConditions,
                    Choices = choices.MoveToImmutable(),
                });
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

    private static ImmutableArray<EventDefinition> ReadEventDefinitions(
        ref SectionPayloadReader reader,
        EffectRegistry registry)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 16);
        var builder = ImmutableArray.CreateBuilder<EventDefinition>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var oneAtATime = reader.ReadBool();
            var pageCount = reader.ReadUInt32();
            reader.EnsureCount(pageCount, 8);
            var pages = ImmutableArray.CreateBuilder<EventPage>(checked((int)pageCount));
            for (var p = 0; p < pageCount; p++)
            {
                pages.Add(new EventPage
                {
                    Conditions = ReadConditionList(ref reader),
                    Trigger = ReadEnumValue<EventTrigger>(reader.ReadByte(), "event trigger", reader.Offset),
                    About = reader.ReadString(),
                    Help = new LocalizationKey(reader.ReadString()),
                    Values = ReadStrings(ref reader),
                    CooldownSeconds = reader.ReadInt32(),
                    Picture = new AssetId(reader.ReadGuid()),
                    Blocks = reader.ReadBool(),
                    HoldsPlayer = reader.ReadBool(),
                    Layer = ReadEnumValue<EventLayer>(reader.ReadByte(), "event layer", reader.Offset),
                    Commands = ReadCommands(ref reader, registry, 0),
                });
            }

            builder.Add(new EventDefinition
            {
                Id = new ContentId<EventDefinition>(RequireIdentity(id, "event")),
                Name = name,
                Description = description,
                OneAtATime = oneAtATime,
                Pages = pages.MoveToImmutable(),
            });
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<string> ReadStrings(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, sizeof(int));
        var values = ImmutableArray.CreateBuilder<string>(checked((int)count));
        for (var index = 0; index < count; index++)
        {
            values.Add(reader.ReadString());
        }

        return values.MoveToImmutable();
    }

    private static ImmutableArray<EventCommand> ReadCommands(
        ref SectionPayloadReader reader,
        EffectRegistry registry,
        int depth)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 1);
        if (depth > EventDefinition.MaxDepth || count > EventDefinition.MaxCommands)
        {
            throw new SectionDecodeException("An event page holds too many or too deeply nested commands.", reader.Offset);
        }

        var builder = ImmutableArray.CreateBuilder<EventCommand>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            switch (reader.ReadByte())
            {
                case 1:
                    builder.Add(new EffectsCommand(ReadEffectList(ref reader, registry)));
                    break;
                case 2:
                    builder.Add(new SayCommand(new LocalizationKey(reader.ReadString())));
                    break;
                case 3:
                    var question = new LocalizationKey(reader.ReadString());
                    var choiceCount = reader.ReadUInt32();
                    reader.EnsureCount(choiceCount, 8);
                    var choices = ImmutableArray.CreateBuilder<EventChoice>(checked((int)choiceCount));
                    for (var c = 0; c < choiceCount; c++)
                    {
                        var text = new LocalizationKey(reader.ReadString());
                        var conditions = ReadConditionList(ref reader);
                        choices.Add(new EventChoice(text, conditions, ReadCommands(ref reader, registry, depth + 1)));
                    }

                    builder.Add(new ChoicesCommand(question, choices.MoveToImmutable()));
                    break;
                case 4:
                    var test = ReadConditionList(ref reader);
                    var then = ReadCommands(ref reader, registry, depth + 1);
                    builder.Add(new IfCommand(test, then, ReadCommands(ref reader, registry, depth + 1)));
                    break;
                case 5:
                    builder.Add(new WaitCommand(reader.ReadInt32()));
                    break;
                case 6:
                    builder.Add(new EndCommand());
                    break;
                case 7:
                    builder.Add(new RepeatCommand(ReadCommands(ref reader, registry, depth + 1)));
                    break;
                case 8:
                    builder.Add(new BreakCommand());
                    break;
                case 9:
                    builder.Add(new NoticeCommand(new LocalizationKey(reader.ReadString())));
                    break;
                case 11:
                    builder.Add(new CallCommand(new ContentId<EventDefinition>(reader.ReadGuid())));
                    break;
                case 10:
                    builder.Add(new SoundCommand(new AssetId(reader.ReadGuid())));
                    break;
                case 12:
                    builder.Add(new ShopCommand(new ContentId<ShopDefinition>(reader.ReadGuid())));
                    break;
                case 13:
                    var walker = new ContentId<NpcDefinition>(reader.ReadGuid());
                    var way = (Direction)reader.ReadByte();
                    builder.Add(new WalkCommand(walker, way, reader.ReadInt32()));
                    break;
                case 14:
                    var turner = new ContentId<NpcDefinition>(reader.ReadGuid());
                    builder.Add(new FaceCommand(turner, (Direction)reader.ReadByte()));
                    break;
                case 15:
                    builder.Add(new MusicCommand(new AssetId(reader.ReadGuid())));
                    break;
                case 16:
                    var visual = new ContentId<VisualEffectDefinition>(reader.ReadGuid());
                    var atEvent = reader.ReadBool();
                    builder.Add(new VisualCommand(visual, atEvent, new ContentId<NpcDefinition>(reader.ReadGuid())));
                    break;
                case 17:
                    var spawned = new ContentId<NpcDefinition>(reader.ReadGuid());
                    builder.Add(new SpawnNpcCommand(spawned, reader.ReadInt32()));
                    break;
                case 18:
                    builder.Add(new RemoveNpcCommand(new ContentId<NpcDefinition>(reader.ReadGuid())));
                    break;
                case 19:
                    var hidden = new ContentId<NpcDefinition>(reader.ReadGuid());
                    builder.Add(new HideNpcCommand(hidden, reader.ReadBool()));
                    break;
                case 20:
                    builder.Add(new LookCommand(new ContentId<LookDefinition>(reader.ReadGuid())));
                    break;
                case 21:
                    builder.Add(new TitleCommand(new LocalizationKey(reader.ReadString())));
                    break;
                case 22:
                    var colored = reader.ReadBool();
                    var tint = new LookTint(reader.ReadByte(), reader.ReadByte(), reader.ReadByte());
                    builder.Add(new NameColorCommand(colored ? tint : null));
                    break;
                case 23:
                    var quest = new ContentId<QuestDefinition>(reader.ReadGuid());
                    builder.Add(new QuestCommand(quest, reader.ReadBool()));
                    break;
                default:
                    throw new SectionDecodeException("An event command kind is not known.", reader.Offset);
            }
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<Condition> ReadConditionList(ref SectionPayloadReader reader)
    {
        var json = reader.ReadString();
        if (string.IsNullOrEmpty(json))
        {
            return ImmutableArray<Condition>.Empty;
        }

        if (!ConditionJson.TryDeserializeList(json, out var conditions, out var error))
        {
            throw new SectionDecodeException(error ?? "Invalid condition list.", reader.Offset);
        }

        return conditions;
    }

    private static DialogueCondition ReadCondition(ref SectionPayloadReader reader)
    {
        var quest = ReadOptionalId<QuestDefinition>(ref reader);
        var state = ReadEnumValue<QuestState>(reader.ReadByte(), "quest state", reader.Offset);
        return new DialogueCondition(quest, state, reader.ReadInt32());
    }

    private static ImmutableArray<VisualEffectDefinition> ReadVisualEffects(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 24);
        var builder = ImmutableArray.CreateBuilder<VisualEffectDefinition>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var groupCount = reader.ReadUInt32();
            reader.EnsureCount(groupCount, 64);
            var groups = ImmutableArray.CreateBuilder<VisualEffectParticles>(checked((int)groupCount));
            for (var group = 0; group < groupCount; group++)
            {
                groups.Add(new VisualEffectParticles
                {
                    Picture = ReadOptionalAsset(ref reader),
                    Anchor = ReadEnumValue<VisualEffectAnchor>(reader.ReadByte(), "particle anchor", reader.Offset),
                    OffsetX = reader.ReadInt32(),
                    OffsetY = reader.ReadInt32(),
                    StartMs = reader.ReadInt32(),
                    EmitMs = reader.ReadInt32(),
                    Count = reader.ReadInt32(),
                    LifeMs = reader.ReadInt32(),
                    AreaRadius = reader.ReadInt32(),
                    Direction = reader.ReadInt32(),
                    Spread = reader.ReadInt32(),
                    Speed = reader.ReadInt32(),
                    Gravity = reader.ReadInt32(),
                    SizeStart = reader.ReadInt32(),
                    SizeEnd = reader.ReadInt32(),
                    ColorStart = ReadTint(ref reader),
                    ColorEnd = ReadTint(ref reader),
                    Follows = reader.ReadBool(),
                    Turns = reader.ReadBool(),
                    Additive = reader.ReadBool(),
                    Depth = ReadEnumValue<VisualEffectDepth>(reader.ReadByte(), "particle depth", reader.Offset),
                    GlowsInDark = reader.ReadBool(),
                });
            }

            var pictureCount = reader.ReadUInt32();
            reader.EnsureCount(pictureCount, 52);
            var pictures = ImmutableArray.CreateBuilder<VisualEffectPicture>(checked((int)pictureCount));
            for (var picture = 0; picture < pictureCount; picture++)
            {
                pictures.Add(new VisualEffectPicture
                {
                    Picture = new AssetId(reader.ReadGuid()),
                    Columns = reader.ReadInt32(),
                    Rows = reader.ReadInt32(),
                    FrameMs = reader.ReadInt32(),
                    StartMs = reader.ReadInt32(),
                    DurationMs = reader.ReadInt32(),
                    Anchor = ReadEnumValue<VisualEffectAnchor>(reader.ReadByte(), "picture anchor", reader.Offset),
                    OffsetX = reader.ReadInt32(),
                    OffsetY = reader.ReadInt32(),
                    ScalePercent = reader.ReadInt32(),
                    Tint = ReadTint(ref reader),
                    Additive = reader.ReadBool(),
                    Depth = ReadEnumValue<VisualEffectDepth>(reader.ReadByte(), "picture depth", reader.Offset),
                    GlowsInDark = reader.ReadBool(),
                    Follows = reader.ReadBool(),
                    Turns = reader.ReadBool(),
                });
            }

            builder.Add(new VisualEffectDefinition
            {
                Id = new ContentId<VisualEffectDefinition>(RequireIdentity(id, "visual effect")),
                Name = name,
                Description = description,
                Particles = groups.MoveToImmutable(),
                Pictures = pictures.MoveToImmutable(),
                LightRadius = reader.ReadInt32(),
                LightColor = ReadTint(ref reader),
                LightStartMs = reader.ReadInt32(),
                LightMs = reader.ReadInt32(),
                LightFlickers = reader.ReadBool(),
                ShakePixels = reader.ReadInt32(),
                ShakeMs = reader.ReadInt32(),
                FlashOpacity = reader.ReadInt32(),
                FlashColor = ReadTint(ref reader),
                FlashMs = reader.ReadInt32(),
                Sound = ReadOptionalAsset(ref reader),
                SoundDelayMs = reader.ReadInt32(),
                Priority = ReadEnumValue<VisualEffectPriority>(reader.ReadByte(), "effect priority", reader.Offset),
                Moment = ReadEnumValue<VisualEffectMoment>(reader.ReadByte(), "effect moment", reader.Offset),
                HitStopMs = reader.ReadInt32(),
                PushPixels = reader.ReadInt32(),
                VictimFlashMs = reader.ReadInt32(),
            });
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<LootTableDefinition> ReadLootTables(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 24);
        var builder = ImmutableArray.CreateBuilder<LootTableDefinition>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var rolls = reader.ReadInt32();
            var noRepeats = reader.ReadBool();
            var entryCount = reader.ReadUInt32();
            reader.EnsureCount(entryCount, 18);
            var entries = ImmutableArray.CreateBuilder<LootTableEntry>(checked((int)entryCount));
            for (var entry = 0; entry < entryCount; entry++)
            {
                entries.Add(new LootTableEntry
                {
                    Item = ReadOptionalId<ItemDefinition>(ref reader),
                    Table = ReadOptionalId<LootTableDefinition>(ref reader),
                    Weight = reader.ReadInt32(),
                    ChancePerMille = reader.ReadInt32(),
                    MinAmount = reader.ReadInt32(),
                    MaxAmount = reader.ReadInt32(),
                    Conditions = ReadConditionList(ref reader),
                });
            }

            builder.Add(new LootTableDefinition
            {
                Id = new ContentId<LootTableDefinition>(RequireIdentity(id, "loot table")),
                Name = name,
                Description = description,
                Rolls = rolls,
                NoRepeats = noRepeats,
                Entries = entries.MoveToImmutable(),
            });
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<StatDefinition> ReadStatDefinitions(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 24);
        var builder = ImmutableArray.CreateBuilder<StatDefinition>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var key = reader.ReadString();
            var shortName = ReadOptionalString(ref reader);
            var icon = ReadOptionalAsset(ref reader);
            var minimum = reader.ReadInt32();
            var maximum = reader.ReadInt32();
            var starting = reader.ReadInt32();
            var spendable = reader.ReadBool();
            var hasFormula = reader.ReadBool();
            var formula = hasFormula ? reader.ReadString() : null;
            var sortOrder = reader.ReadInt32();
            builder.Add(new StatDefinition
            {
                Id = new ContentId<StatDefinition>(RequireIdentity(id, "stat")),
                Name = name,
                Description = description,
                Key = key,
                ShortName = shortName,
                Icon = icon,
                Minimum = minimum,
                Maximum = maximum,
                StartingValue = starting,
                Spendable = spendable,
                Formula = formula,
                SortOrder = sortOrder,
            });
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<VitalDefinition> ReadVitalDefinitions(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 48);
        var builder = ImmutableArray.CreateBuilder<VitalDefinition>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var key = reader.ReadString();
            var shortName = ReadOptionalString(ref reader);
            var icon = ReadOptionalAsset(ref reader);
            var color = ReadTint(ref reader);
            var maximum = reader.ReadInt32();
            var starting = reader.ReadInt32();
            var atZero = ReadEnumValue<VitalZeroBehaviour>(reader.ReadByte(), "vital zero behaviour", reader.Offset);
            var zeroEventKey = reader.ReadBool() ? reader.ReadString() : null;
            var combat = ReadRegen(ref reader);
            var resting = ReadRegen(ref reader);
            var moving = ReadRegen(ref reader);
            var decayAmount = reader.ReadInt32();
            var decayInterval = reader.ReadInt32();
            var sortOrder = reader.ReadInt32();
            builder.Add(new VitalDefinition
            {
                Id = new ContentId<VitalDefinition>(RequireIdentity(id, "vital")),
                Name = name,
                Description = description,
                Key = key,
                ShortName = shortName,
                Icon = icon,
                Color = color,
                Maximum = maximum,
                StartingAmount = starting,
                AtZero = atZero,
                ZeroEventKey = zeroEventKey,
                CombatRegen = combat,
                RestingRegen = resting,
                MovingRegen = moving,
                DecayAmount = decayAmount,
                DecayIntervalTicks = decayInterval,
                SortOrder = sortOrder,
            });
        }

        return builder.MoveToImmutable();
    }

    private static VitalRegenRules ReadRegen(ref SectionPayloadReader reader) =>
        new(reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());

    private static ImmutableArray<EquipmentSlotDefinition> ReadEquipmentSlotDefinitions(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 32);
        var builder = ImmutableArray.CreateBuilder<EquipmentSlotDefinition>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var key = reader.ReadString();
            var shortName = ReadOptionalString(ref reader);
            var icon = ReadOptionalAsset(ref reader);
            var position = reader.ReadInt32();
            var categoryCount = reader.ReadUInt32();
            reader.EnsureCount(categoryCount, 16);
            var categories = ImmutableArray.CreateBuilder<ContentId<ItemCategoryDefinition>>(checked((int)categoryCount));
            for (var c = 0; c < categoryCount; c++)
            {
                categories.Add(new ContentId<ItemCategoryDefinition>(RequireIdentity(reader.ReadGuid(), "slot category")));
            }

            var copies = reader.ReadInt32();
            var lookRole = ReadEnumValue<LookLayerRole>(reader.ReadByte(), "look layer role", reader.Offset);
            var requiredLevel = reader.ReadInt32();
            var requiredStatKey = reader.ReadBool() ? reader.ReadString() : null;
            var requiredStatValue = reader.ReadInt32();
            var sortOrder = reader.ReadInt32();
            builder.Add(new EquipmentSlotDefinition
            {
                Id = new ContentId<EquipmentSlotDefinition>(RequireIdentity(id, "equipment slot")),
                Name = name,
                Description = description,
                Key = key,
                ShortName = shortName,
                Icon = icon,
                Position = position,
                Categories = categories.MoveToImmutable(),
                Copies = copies,
                LookRole = lookRole,
                RequiredLevel = requiredLevel,
                SortOrder = sortOrder,
            });
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<ItemCategoryDefinition> ReadItemCategoryDefinitions(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 20);
        var builder = ImmutableArray.CreateBuilder<ItemCategoryDefinition>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var key = reader.ReadString();
            var icon = ReadOptionalAsset(ref reader);
            var parent = ReadOptionalId<ItemCategoryDefinition>(ref reader);
            var sortOrder = reader.ReadInt32();
            var showAsFilter = reader.ReadBool();
            builder.Add(new ItemCategoryDefinition
            {
                Id = new ContentId<ItemCategoryDefinition>(RequireIdentity(id, "item category")),
                Name = name,
                Description = description,
                Key = key,
                Icon = icon,
                Parent = parent,
                SortOrder = sortOrder,
                ShowAsFilter = showAsFilter,
            });
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<DamageTypeDefinition> ReadDamageTypeDefinitions(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 24);
        var builder = ImmutableArray.CreateBuilder<DamageTypeDefinition>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var key = reader.ReadString();
            var category = (DamageCategory)reader.ReadByte();
            var icon = ReadOptionalAsset(ref reader);
            var color = ReadTint(ref reader);
            var hitSound = ReadOptionalAsset(ref reader);
            var hitEffect = ReadOptionalAsset(ref reader);
            builder.Add(new DamageTypeDefinition
            {
                Id = new ContentId<DamageTypeDefinition>(RequireIdentity(id, "damage type")),
                Name = name,
                Description = description,
                Key = key,
                Category = category,
                Icon = icon,
                Color = color,
                HitSound = hitSound,
                HitEffect = hitEffect,
            });
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<RarityDefinition> ReadRarityDefinitions(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 24);
        var builder = ImmutableArray.CreateBuilder<RarityDefinition>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var key = reader.ReadString();
            var color = ReadTint(ref reader);
            var sortOrder = reader.ReadInt32();
            var dropSound = ReadOptionalAsset(ref reader);
            var groundLight = reader.ReadInt32();
            builder.Add(new RarityDefinition
            {
                Id = new ContentId<RarityDefinition>(RequireIdentity(id, "rarity")),
                Name = name,
                Description = description,
                Key = key,
                Color = color,
                SortOrder = sortOrder,
                DropSound = dropSound,
                GroundLight = groundLight,
            });
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<WeatherDefinition> ReadWeatherDefinitions(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 24);
        var builder = ImmutableArray.CreateBuilder<WeatherDefinition>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            builder.Add(new WeatherDefinition
            {
                Id = new ContentId<WeatherDefinition>(RequireIdentity(id, "weather")),
                Name = name,
                Description = description,
                Picture = ReadOptionalAsset(ref reader),
                Color = ReadTint(ref reader),
                Particles = reader.ReadInt32(),
                Width = reader.ReadInt32(),
                Length = reader.ReadInt32(),
                FallSpeed = reader.ReadInt32(),
                Wind = reader.ReadInt32(),
                Sway = reader.ReadInt32(),
                Splashes = reader.ReadBool(),
                Darkness = reader.ReadInt32(),
                FogPicture = ReadOptionalAsset(ref reader),
                FogOpacity = reader.ReadInt32(),
                LightningPerMinute = reader.ReadInt32(),
                Sound = ReadOptionalAsset(ref reader),
                Thunder = ReadOptionalAsset(ref reader),
            });
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<VariableDefinition> ReadVariableDefinitions(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 24);
        var builder = ImmutableArray.CreateBuilder<VariableDefinition>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var key = reader.ReadString();
            var folder = reader.ReadBool() ? reader.ReadString() : null;
            var kind = ReadEnumValue<VariableType>(reader.ReadByte(), "variable kind", reader.Offset);
            var scope = ReadEnumValue<VariableScope>(reader.ReadByte(), "variable scope", reader.Offset);
            var lifetime = ReadEnumValue<VariableLifetime>(reader.ReadByte(), "variable lifetime", reader.Offset);
            var defaultSwitch = reader.ReadBool();
            var defaultNumber = unchecked((long)reader.ReadUInt64());
            var defaultText = reader.ReadString();
            long? minValue = reader.ReadBool() ? unchecked((long)reader.ReadUInt64()) : null;
            long? maxValue = reader.ReadBool() ? unchecked((long)reader.ReadUInt64()) : null;
            var clientVisible = reader.ReadBool();
            var trackLeaderboard = reader.ReadBool();
            builder.Add(new VariableDefinition
            {
                Id = new ContentId<VariableDefinition>(RequireIdentity(id, "variable")),
                Name = name,
                Description = description,
                Key = key,
                Folder = folder,
                Kind = kind,
                Scope = scope,
                Lifetime = lifetime,
                DefaultSwitch = defaultSwitch,
                DefaultNumber = defaultNumber,
                DefaultText = defaultText,
                MinValue = minValue,
                MaxValue = maxValue,
                ClientVisible = clientVisible,
                TrackLeaderboard = trackLeaderboard,
            });
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<StatusDefinition> ReadStatusDefinitions(
        ref SectionPayloadReader reader,
        EffectRegistry registry)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 32);
        var builder = ImmutableArray.CreateBuilder<StatusDefinition>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var key = reader.ReadString();
            var icon = new AssetId(reader.ReadGuid());
            var polarity = ReadEnumValue<StatusPolarity>(reader.ReadByte(), "status polarity", reader.Offset);
            var category = ReadEnumValue<StatusCategory>(reader.ReadByte(), "status category", reader.Offset);
            var preset = ReadEnumValue<StatusPreset>(reader.ReadByte(), "status preset", reader.Offset);
            LookTint? tint = reader.ReadBool() ? ReadTint(ref reader) : null;
            var durationTicks = reader.ReadInt32();
            var countsOffline = reader.ReadBool();
            var endTriggers = (StatusEndTrigger)reader.ReadUInt16();
            var stacking = ReadEnumValue<StatusStackRule>(reader.ReadByte(), "status stacking", reader.Offset);
            var maxStacks = reader.ReadInt32();
            var maxDurationTicks = reader.ReadInt32();
            var restrictions = (StatusRestriction)reader.ReadUInt16();
            var moveSpeedPercent = reader.ReadInt32();
            var shieldAmount = reader.ReadInt32();
            var periodicIntervalTicks = reader.ReadInt32();
            var periodicDamage = reader.ReadInt32();
            var periodicDamageType = ReadOptionalId<DamageTypeDefinition>(ref reader);
            var periodicHeal = reader.ReadInt32();
            var lightRadiusTiles = reader.ReadInt32();
            var resistStatKey = reader.ReadString();
            var resistPerPointPerMille = reader.ReadInt32();
            var diminishingReturns = reader.ReadBool();
            var modifiers = ReadAttributeModifiers(ref reader);
            var statModifiers = ReadStatModifiers(ref reader);
            var onStart = ReadEffectList(ref reader, registry);
            var onEnd = ReadEffectList(ref reader, registry);
            var onMaxStack = ReadEffectList(ref reader, registry);
            var onHit = ReadEffectList(ref reader, registry);
            var whenHit = ReadEffectList(ref reader, registry);
            var visual = ReadOptionalId<VisualEffectDefinition>(ref reader);

            builder.Add(new StatusDefinition
            {
                Id = new ContentId<StatusDefinition>(RequireIdentity(id, "status")),
                Name = name,
                Description = description,
                Key = key,
                Icon = icon,
                Polarity = polarity,
                Category = category,
                Preset = preset,
                Tint = tint,
                DurationTicks = durationTicks,
                CountsOffline = countsOffline,
                EndTriggers = endTriggers,
                Stacking = stacking,
                MaxStacks = maxStacks,
                MaxDurationTicks = maxDurationTicks,
                Restrictions = restrictions,
                MoveSpeedPercent = moveSpeedPercent,
                ShieldAmount = shieldAmount,
                PeriodicIntervalTicks = periodicIntervalTicks,
                PeriodicDamage = periodicDamage,
                PeriodicDamageType = periodicDamageType,
                PeriodicHeal = periodicHeal,
                LightRadiusTiles = lightRadiusTiles,
                ResistStatKey = resistStatKey,
                ResistPerPointPerMille = resistPerPointPerMille,
                DiminishingReturns = diminishingReturns,
                Modifiers = modifiers,
                StatModifiers = statModifiers,
                OnStartEffects = onStart,
                OnEndEffects = onEnd,
                OnMaxStackEffects = onMaxStack,
                OnHitEffects = onHit,
                WhenHitEffects = whenHit,
                Visual = visual,
            });
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<SpellDefinition> ReadSpellDefinitions(
        ref SectionPayloadReader reader,
        EffectRegistry registry)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 32);
        var builder = ImmutableArray.CreateBuilder<SpellDefinition>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            var (id, name, description) = ReadCommon(ref reader);
            var spell = new SpellDefinition
            {
                Id = new ContentId<SpellDefinition>(RequireIdentity(id, "spell")),
                Name = name,
                Description = description,
                Key = reader.ReadString(),
                Icon = new AssetId(reader.ReadGuid()),
                School = reader.ReadString(),
                Target = ReadEnumValue<SpellTarget>(reader.ReadByte(), "spell target", reader.Offset),
                RangeTiles = reader.ReadInt32(),
                RadiusTiles = reader.ReadInt32(),
                MaxTargets = reader.ReadInt32(),
                ManaCost = reader.ReadInt32(),
                HealthCost = reader.ReadInt32(),
                CostItem = ReadOptionalId<ItemDefinition>(ref reader),
                CostItemCount = reader.ReadInt32(),
                CastTicks = reader.ReadInt32(),
                CooldownTicks = reader.ReadInt32(),
                CooldownGroup = reader.ReadString(),
                MoveWhileCasting = reader.ReadBool(),
                InterruptedByDamage = reader.ReadBool(),
                LearnAtLevel = reader.ReadInt32(),
                ProjectileSpeed = reader.ReadInt32(),
                ProjectilePierce = reader.ReadInt32(),
                ProjectileHoming = reader.ReadBool(),
                ProjectileSprite = new AssetId(reader.ReadGuid()),
                CastSound = new AssetId(reader.ReadGuid()),
                CastingVisual = ReadOptionalId<VisualEffectDefinition>(ref reader),
                CastVisual = ReadOptionalId<VisualEffectDefinition>(ref reader),
                ProjectileVisual = ReadOptionalId<VisualEffectDefinition>(ref reader),
                ImpactVisual = ReadOptionalId<VisualEffectDefinition>(ref reader),
            };

            var classes = reader.ReadUInt32();
            reader.EnsureCount(classes, 16);
            var classIds = ImmutableArray.CreateBuilder<ContentId<ClassDefinition>>(checked((int)classes));
            for (var c = 0; c < classes; c++)
            {
                classIds.Add(new ContentId<ClassDefinition>(RequireIdentity(reader.ReadGuid(), "spell class")));
            }

            builder.Add(spell with
            {
                Classes = classIds.MoveToImmutable(),
                Effects = ReadEffectList(ref reader, registry),
                CasterEffects = ReadEffectList(ref reader, registry),
                Conditions = ReadConditionList(ref reader),
            });
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<Effect> ReadEffectList(ref SectionPayloadReader reader, EffectRegistry registry)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 4);
        var builder = ImmutableArray.CreateBuilder<Effect>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            builder.Add(ReadEffect(ref reader, registry));
        }

        return builder.MoveToImmutable();
    }

    private static LookTint ReadTint(ref SectionPayloadReader reader) =>
        new(reader.ReadByte(), reader.ReadByte(), reader.ReadByte(), reader.ReadByte());

    private static AssetId? ReadOptionalAsset(ref SectionPayloadReader reader)
    {
        var present = reader.ReadBool();
        var value = reader.ReadGuid();
        return present ? new AssetId(RequireIdentity(value, "asset")) : null;
    }

    private static ImmutableArray<AttributeModifier> ReadAttributeModifiers(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 6);
        var builder = ImmutableArray.CreateBuilder<AttributeModifier>(checked((int)count));
        for (var index = 0; index < count; index++)
        {
            var attribute = reader.ReadByte();
            if (!Enum.IsDefined(typeof(AttributeKind), (int)attribute))
            {
                throw new SectionDecodeException(
                    FormattableString.Invariant($"The attribute kind {attribute} is not defined."),
                    reader.Offset);
            }

            var amount = reader.ReadInt32();
            var (percent, perLevel) = ReadModifierFlags(ref reader);
            builder.Add(new AttributeModifier((AttributeKind)attribute, amount, percent, perLevel));
        }

        return builder.MoveToImmutable();
    }

    private static ImmutableArray<StatModifier> ReadStatModifiers(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 6);
        var builder = ImmutableArray.CreateBuilder<StatModifier>(checked((int)count));
        for (var index = 0; index < count; index++)
        {
            var key = reader.ReadString();
            var amount = reader.ReadInt32();
            var (percent, perLevel) = ReadModifierFlags(ref reader);
            builder.Add(new StatModifier(key, amount, percent, perLevel));
        }

        return builder.MoveToImmutable();
    }

    private static (bool Percent, bool PerLevel) ReadModifierFlags(ref SectionPayloadReader reader)
    {
        var flags = reader.ReadByte();
        if ((flags & ~3) != 0)
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"The modifier flags {flags} are not defined."),
                reader.Offset);
        }

        return ((flags & 1) != 0, (flags & 2) != 0);
    }

    private static ImmutableArray<DamageResistance> ReadResistances(ref SectionPayloadReader reader)
    {
        var count = reader.ReadUInt32();
        reader.EnsureCount(count, 20);
        var builder = ImmutableArray.CreateBuilder<DamageResistance>(checked((int)count));
        for (var i = 0; i < count; i++)
        {
            builder.Add(new DamageResistance(
                new ContentId<DamageTypeDefinition>(RequireIdentity(reader.ReadGuid(), "damage type")),
                reader.ReadInt32()));
        }

        return builder.MoveToImmutable();
    }

    private static ContentId<T>? ReadOptionalId<T>(ref SectionPayloadReader reader)
        where T : Definition<T>
    {
        var present = reader.ReadBool();
        var value = reader.ReadGuid();
        return present ? new ContentId<T>(RequireIdentity(value, "reference")) : null;
    }

    private static MapId? ReadOptionalMap(ref SectionPayloadReader reader)
    {
        var present = reader.ReadBool();
        var value = reader.ReadGuid();
        return present ? new MapId(RequireIdentity(value, "map reference")) : null;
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
            var repeat = ReadEnumValue<QuestRepeat>(reader.ReadByte(), "quest repeat", reader.Offset);
            var objectiveCount = reader.ReadUInt32();
            reader.EnsureCount(objectiveCount, 8);
            var objectives = ImmutableArray.CreateBuilder<QuestObjective>(checked((int)objectiveCount));
            for (var o = 0; o < objectiveCount; o++)
            {
                objectives.Add(new QuestObjective(
                    ReadOptionalId<NpcDefinition>(ref reader),
                    ReadOptionalId<ItemDefinition>(ref reader),
                    reader.ReadInt32(),
                    ReadOptionalId<NpcDefinition>(ref reader),
                    ReadOptionalMap(ref reader),
                    reader.ReadString() is { Length: > 0 } variable ? variable : null,
                    reader.ReadString() is { Length: > 0 } label ? new LocalizationKey(label) : LocalizationKey.Empty));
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

            var startConditions = ReadConditionList(ref reader);
            var completeConditions = ReadConditionList(ref reader);

            builder.Add(new QuestDefinition
            {
                Id = new ContentId<QuestDefinition>(RequireIdentity(id, "quest")),
                Name = name,
                Description = description,
                MinLevel = minLevel,
                Requires = requires,
                Repeat = repeat,
                Objectives = objectives.MoveToImmutable(),
                Experience = experience,
                Rewards = rewards.MoveToImmutable(),
                StartConditions = startConditions,
                CompleteConditions = completeConditions,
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
        var underlying = Enum.GetUnderlyingType(typeof(TEnum));
        object converted;
        try
        {
            converted = Convert.ChangeType(raw, underlying, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (OverflowException)
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"The {name} value {raw} is not defined."),
                offset);
        }

        if (!Enum.IsDefined(typeof(TEnum), converted))
        {
            throw new SectionDecodeException(
                FormattableString.Invariant($"The {name} value {raw} is not defined."),
                offset);
        }

        return (TEnum)Enum.ToObject(typeof(TEnum), converted);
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
