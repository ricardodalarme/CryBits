using CryBits.Content.Localization;
using System.Globalization;
using CryBits.Content.Definitions;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using System.Collections.Immutable;

namespace CryBits.Editor.Panels.Definitions.Forms;

/// <summary>
/// The form descriptions the editor generates, with hooks for modules to replace a field or a whole
/// form.
/// </summary>
/// <remarks>
/// Built-in definitions carry authored labels, help, ranges and list columns. Any other definition type
/// gets a usable form from reflection with no editor code. A module can call
/// <see cref="ReplaceField{T}(string, DefinitionFieldSpec)"/> to improve one field or
/// <see cref="RegisterForm{T}(DefinitionFormSchema)"/> to replace the entire form.
/// </remarks>
public sealed class DefinitionFormRegistry
{
    private readonly Dictionary<Type, DefinitionFormSchema> _schemas = [];

    /// <summary>The editor's shared registry with the built-in schemas registered.</summary>
    public static DefinitionFormRegistry Default { get; } = CreateDefault();

    /// <summary>Creates a registry preloaded with the built-in schemas.</summary>
    public static DefinitionFormRegistry CreateDefault()
    {
        var registry = new DefinitionFormRegistry();
        registry.RegisterForm<ClassDefinition>(BuiltInSchemas.Class());
        registry.RegisterForm<ItemDefinition>(BuiltInSchemas.Item());
        registry.RegisterForm<NpcDefinition>(BuiltInSchemas.Npc());
        registry.RegisterForm<ShopDefinition>(BuiltInSchemas.Shop());
        registry.RegisterForm<QuestDefinition>(BuiltInSchemas.Quest());
        registry.RegisterForm<VariableDefinition>(BuiltInSchemas.Variable());
        registry.RegisterForm<StatusDefinition>(BuiltInSchemas.Status());
        registry.RegisterForm<SpellDefinition>(BuiltInSchemas.Spell());
        registry.RegisterForm<LootTableDefinition>(BuiltInSchemas.LootTable());
        registry.RegisterForm<VisualEffectDefinition>(BuiltInSchemas.VisualEffect());
        return registry;
    }

    /// <summary>Creates an empty registry. Unknown types still get an automatic reflected form.</summary>
    public DefinitionFormRegistry()
    {
    }

    /// <summary>Returns the schema of a definition type, generating one reflectively when absent.</summary>
    public DefinitionFormSchema SchemaFor(Type definitionType)
    {
        ArgumentNullException.ThrowIfNull(definitionType);
        return _schemas.TryGetValue(definitionType, out var schema)
            ? schema
            : DefinitionFormSchema.Auto(definitionType);
    }

    /// <summary>Returns the schema of a definition type.</summary>
    public DefinitionFormSchema SchemaFor<T>()
        where T : Definition<T> =>
        SchemaFor(typeof(T));

    /// <summary>Registers or replaces the whole form of a definition type.</summary>
    public DefinitionFormRegistry RegisterForm<T>(DefinitionFormSchema schema)
        where T : Definition<T>
    {
        ArgumentNullException.ThrowIfNull(schema);
        if (schema.DefinitionType != typeof(T))
        {
            throw new ArgumentException(
                FormattableString.Invariant(
                    $"The schema describes '{schema.DefinitionType.Name}', not '{typeof(T).Name}'."),
                nameof(schema));
        }

        _schemas[typeof(T)] = schema;
        return this;
    }

    /// <summary>Replaces one field of a definition type, keeping the field order.</summary>
    public DefinitionFormRegistry ReplaceField<T>(string existingName, DefinitionFieldSpec replacement)
        where T : Definition<T>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(existingName);
        ArgumentNullException.ThrowIfNull(replacement);
        var schema = SchemaFor<T>();
        var fields = schema.Fields.ToList();
        var index = fields.FindIndex(field => string.Equals(field.Name, existingName, StringComparison.Ordinal));
        if (index < 0)
        {
            fields.Add(replacement);
        }
        else
        {
            fields[index] = replacement;
        }

        _schemas[typeof(T)] = DefinitionFormSchema.Create(typeof(T), fields);
        return this;
    }

    /// <summary>Adds a field that the definition does not have in its reflected form.</summary>
    public DefinitionFormRegistry AddField<T>(DefinitionFieldSpec field)
        where T : Definition<T>
    {
        ArgumentNullException.ThrowIfNull(field);
        _schemas[typeof(T)] = SchemaFor<T>().WithField(field);
        return this;
    }
}

/// <summary>The declarative metadata of the engine's own definition types.</summary>
internal static class BuiltInSchemas
{
    internal static DefinitionFormSchema Class()
    {
        var builder = new DefinitionFormSchemaBuilder<ClassDefinition>();
        builder
            .Localized(
                "Name", "Name", "General",
                "The class name players read when choosing a class.",
                static definition => definition.Name,
                static (definition, value) => definition with { Name = value ?? default },
                "class", "name", required: true)
            .Localized(
                "Description", "Description", "General",
                "A short sentence that explains the class.",
                static definition => definition.Description,
                static (definition, value) => definition with { Description = value },
                "class", "description")
            .Asset(
                "Sprite", "Sprite", "Appearance",
                "The sheet drawn for the default avatar.",
                static definition => definition.Sprite,
                static (definition, value) => definition with { Sprite = value })
            .OptionalAsset(
                "FemaleSprite", "Female sprite", "Appearance",
                "The sheet drawn for a female avatar; empty reuses the sprite.",
                static definition => definition.FemaleSprite,
                static (definition, value) => definition with { FemaleSprite = value })
            .Boolean(
                "AllowsMale", "Male", "General",
                "Whether a player may choose the class as male.",
                static definition => definition.AllowedGenders.HasFlag(Gender.Male),
                static (definition, value) => definition with
                {
                    AllowedGenders = value
                        ? definition.AllowedGenders | Gender.Male
                        : definition.AllowedGenders & ~Gender.Male,
                })
            .Boolean(
                "AllowsFemale", "Female", "General",
                "Whether a player may choose the class as female.",
                static definition => definition.AllowedGenders.HasFlag(Gender.Female),
                static (definition, value) => definition with
                {
                    AllowedGenders = value
                        ? definition.AllowedGenders | Gender.Female
                        : definition.AllowedGenders & ~Gender.Female,
                })
            .Integer(
                "BaseStats.Strength", "Strength", "Base stats",
                "The starting strength attribute.",
                static definition => definition.BaseStats.Strength,
                static (definition, value) => definition with
                {
                    BaseStats = definition.BaseStats with { Strength = value },
                })
            .Integer(
                "BaseStats.Endurance", "Endurance", "Base stats",
                "The starting endurance attribute.",
                static definition => definition.BaseStats.Endurance,
                static (definition, value) => definition with
                {
                    BaseStats = definition.BaseStats with { Endurance = value },
                })
            .Integer(
                "BaseStats.Intelligence", "Intelligence", "Base stats",
                "The starting intelligence attribute.",
                static definition => definition.BaseStats.Intelligence,
                static (definition, value) => definition with
                {
                    BaseStats = definition.BaseStats with { Intelligence = value },
                })
            .Integer(
                "BaseStats.Agility", "Agility", "Base stats",
                "The starting agility attribute.",
                static definition => definition.BaseStats.Agility,
                static (definition, value) => definition with
                {
                    BaseStats = definition.BaseStats with { Agility = value },
                })
            .Integer(
                "BaseStats.Will", "Will", "Base stats",
                "The starting will attribute.",
                static definition => definition.BaseStats.Will,
                static (definition, value) => definition with
                {
                    BaseStats = definition.BaseStats with { Will = value },
                })
            .Integer(
                "BaseVitals.Hp", "HP", "Base vitals",
                "The starting hit points.",
                static definition => definition.BaseVitals.Hp,
                static (definition, value) => definition with
                {
                    BaseVitals = definition.BaseVitals with { Hp = value },
                })
            .Integer(
                "BaseVitals.Mp", "MP", "Base vitals",
                "The starting magic points.",
                static definition => definition.BaseVitals.Mp,
                static (definition, value) => definition with
                {
                    BaseVitals = definition.BaseVitals with { Mp = value },
                })
            .Integer(
                "BaseVitals.MaxHp", "Max HP", "Base vitals",
                "The starting maximum hit points.",
                static definition => definition.BaseVitals.MaxHp,
                static (definition, value) => definition with
                {
                    BaseVitals = definition.BaseVitals with { MaxHp = value },
                },
                minimum: 0)
            .Integer(
                "BaseVitals.MaxMp", "Max MP", "Base vitals",
                "The starting maximum magic points.",
                static definition => definition.BaseVitals.MaxMp,
                static (definition, value) => definition with
                {
                    BaseVitals = definition.BaseVitals with { MaxMp = value },
                },
                minimum: 0)
            .Map(
                "StartMap", "Start map", "Spawn",
                "The map a new character of this class appears on.",
                static definition => definition.StartMap,
                static (definition, value) => definition with { StartMap = value })
            .Integer(
                "StartPosition.X", "Start X", "Spawn",
                "The tile column a new character appears on.",
                static definition => definition.StartPosition.X,
                static (definition, value) => definition with
                {
                    StartPosition = definition.StartPosition with { X = value },
                })
            .Integer(
                "StartPosition.Y", "Start Y", "Spawn",
                "The tile row a new character appears on.",
                static definition => definition.StartPosition.Y,
                static (definition, value) => definition with
                {
                    StartPosition = definition.StartPosition with { Y = value },
                })
            .Enum(
                "StartDirection", "Start direction", "Spawn",
                "The direction a new character faces on spawn.",
                static definition => definition.StartDirection,
                static (definition, value) => definition with { StartDirection = value })
            .List(
                "StartingItems", "Starting items", "Spawn",
                "The items a new character receives.",
                static definition => definition.StartingItems,
                static (definition, value) => definition with { StartingItems = value },
                new DefinitionListColumn
                {
                    Name = "Item",
                    DisplayName = "Item",
                    ValueType = typeof(ContentId<ItemDefinition>),
                    Kind = DefinitionFieldKind.Reference,
                    ReferenceKind = DefinitionReferenceKind.Item,
                    ReferenceType = typeof(ItemDefinition),
                    Optional = false,
                },
                new DefinitionListColumn
                {
                    Name = "Amount",
                    DisplayName = "Amount",
                    ValueType = typeof(int),
                    Kind = DefinitionFieldKind.Integer,
                    Optional = false,
                    Minimum = 1,
                    DefaultValue = 1,
                })
            .List(
                "Looks",
                "Looks",
                "Appearance",
                "The looks this class offers when creating a character.",
                static definition => definition.Looks,
                static (definition, value) => definition with { Looks = value },
                LookFormFields.LookColumns())
            .List(
                "Modifiers", "Attribute growth", "Growth",
                "Attribute changes of the class. Tick 'Per level' to add the amount for every level.",
                static definition => definition.Modifiers,
                static (definition, value) => definition with { Modifiers = value },
                new DefinitionListColumn
                {
                    Name = "Kind",
                    DisplayName = "Attribute",
                    ValueType = typeof(AttributeKind),
                    Kind = DefinitionFieldKind.Enum,
                    Optional = false,
                },
                new DefinitionListColumn
                {
                    Name = "Amount",
                    DisplayName = "Amount",
                    ValueType = typeof(int),
                    Kind = DefinitionFieldKind.Integer,
                    Optional = false,
                },
                new DefinitionListColumn
                {
                    Name = "Percent",
                    DisplayName = "Percent",
                    ValueType = typeof(bool),
                    Kind = DefinitionFieldKind.Boolean,
                    Optional = false,
                },
                new DefinitionListColumn
                {
                    Name = "PerLevel",
                    DisplayName = "Per level",
                    ValueType = typeof(bool),
                    Kind = DefinitionFieldKind.Boolean,
                    Optional = false,
                })
            .Integer(
                "StatPointsPerLevel", "Stat points per level", "Growth",
                "Points to spend for each level. -1 uses the number in the game rules.",
                static definition => definition.StatPointsPerLevel ?? -1,
                static (definition, value) => definition with { StatPointsPerLevel = value < 0 ? null : value },
                minimum: -1)
            .Text(
                "ExperienceFormula", "Experience formula", "Growth",
                "Total experience needed for a level, from 'level' and 'base'. Empty uses the game rules.",
                static definition => definition.ExperienceFormula ?? string.Empty,
                static (definition, value) => definition with
                {
                    ExperienceFormula = string.IsNullOrWhiteSpace(value) ? null : value.Trim(),
                })
            .Custom(ClassFormFields.ExperienceTable())
            .Custom(ClassFormFields.LevelRewards())
            .Boolean(
                "Locked", "Locked", "Class change",
                "A locked class cannot be chosen for a new character; it is reached by changing class.",
                static definition => definition.Locked,
                static (definition, value) => definition with { Locked = value })
            .OptionalContent<ClassDefinition>(
                "ParentClass", "Promoted from", "Class change",
                "Only characters of this class may change into it; empty allows every class.",
                static definition => definition.ParentClass,
                static (definition, value) => definition with { ParentClass = value })
            .Integer(
                "RequiredLevel", "Required level", "Class change",
                "The lowest level that may change into this class. 0 means any level.",
                static definition => definition.RequiredLevel,
                static (definition, value) => definition with { RequiredLevel = value },
                minimum: 0)
            .Boolean(
                "KeepLevelOnChange", "Keep level", "Class change",
                "Whether changing into this class keeps the level. Otherwise the character starts again at level 1.",
                static definition => definition.KeepLevelOnChange,
                static (definition, value) => definition with { KeepLevelOnChange = value })
            .Boolean(
                "ResetStatsOnChange", "Return stat points", "Class change",
                "Whether changing into this class returns the spent stat points.",
                static definition => definition.ResetStatsOnChange,
                static (definition, value) => definition with { ResetStatsOnChange = value });
        return builder.Build();
    }

    internal static DefinitionFormSchema Item()
    {
        var builder = new DefinitionFormSchemaBuilder<ItemDefinition>();
        builder
            .Localized(
                "Name", "Name", "General",
                "The item name players read in the inventory.",
                static definition => definition.Name,
                static (definition, value) => definition with { Name = value ?? default },
                "item", "name", required: true)
            .Localized(
                "Description", "Description", "General",
                "A short sentence that explains what the item does.",
                static definition => definition.Description,
                static (definition, value) => definition with { Description = value },
                "item", "description")
            .Asset(
                "Icon", "Icon", "Appearance",
                "The picture drawn for the item.",
                static definition => definition.Icon,
                static (definition, value) => definition with { Icon = value })
            .Enum(
                "Kind", "Kind", "General",
                "The broad category of the item.",
                static definition => definition.Kind,
                static (definition, value) => definition with { Kind = value })
            .Boolean(
                "Stackable", "Stackable", "Inventory",
                "Whether identical items share one inventory slot.",
                static definition => definition.Stackable,
                static (definition, value) => definition with { Stackable = value })
            .Integer(
                "MaxStack", "Max stack", "Inventory",
                "The largest quantity that fits in one slot.",
                static definition => definition.MaxStack,
                static (definition, value) => definition with { MaxStack = value },
                minimum: 1)
            .OptionalEnum(
                "EquipSlot", "Equipment slot", "Equipment",
                "The slot the item occupies when worn; empty when not equipment.",
                static definition => definition.EquipSlot,
                static (definition, value) => definition with { EquipSlot = value })
            .OptionalContent<ClassDefinition>(
                "RequiredClass", "Required class", "Equipment",
                "The class that may use the item; empty allows every class.",
                static definition => definition.RequiredClass,
                static (definition, value) => definition with { RequiredClass = value })
            ;
        AttackFields(builder, static item => item.Weapon, static (item, weapon) => item with { Weapon = weapon });
        builder
            .Integer(
                "Price", "Price", "Trade",
                "The base purchase price in currency units.",
                static definition => definition.Price,
                static (definition, value) => definition with { Price = value },
                minimum: 0)
            .Long(
                "PotionExperience", "Potion experience", "Use",
                "The experience granted when the item is consumed.",
                static definition => definition.PotionExperience,
                static (definition, value) => definition with { PotionExperience = value },
                minimum: 0)
            .List(
                "Modifiers", "Attribute bonuses", "Equipment",
                "The attribute changes the item grants while equipped.",
                static definition => definition.Modifiers,
                static (definition, value) => definition with { Modifiers = value },
                new DefinitionListColumn
                {
                    Name = "Kind",
                    DisplayName = "Attribute",
                    ValueType = typeof(AttributeKind),
                    Kind = DefinitionFieldKind.Enum,
                    Optional = false,
                },
                new DefinitionListColumn
                {
                    Name = "Amount",
                    DisplayName = "Bonus",
                    ValueType = typeof(int),
                    Kind = DefinitionFieldKind.Integer,
                    Optional = false,
                })
            .Custom(RuleLists.EffectField<ItemDefinition>(
                "Effects", "When used", "Use", "What happens when the item is consumed.",
                static item => item.Effects,
                static (item, effects) => item with { Effects = effects }))
            .Custom(RuleLists.ConditionField<ItemDefinition>(
                "UseConditions", "Can be used only when", "Use", "Every condition must hold to consume the item.",
                static item => item.UseConditions,
                static (item, conditions) => item with { UseConditions = conditions }))
            .Boolean(
                "Appearance",
                "Changes look when equipped",
                "Appearance",
                "Whether wearing this item adds or hides look layers.",
                static definition => definition.Appearance is not null,
                static (definition, value) => definition with
                {
                    Appearance = value
                        ? definition.Appearance ?? new ItemAppearance()
                        : null,
                })
            .List(
                "Appearance.AddLayers",
                "Added layers",
                "Appearance",
                "The look layers this item adds while equipped.",
                static definition => definition.Appearance?.AddLayers ?? [],
                static (definition, value) => SetAppearanceLayers(definition, value),
                LookFormFields.LayerColumns())
            .List(
                "Appearance.HideRoles",
                "Hidden roles",
                "Appearance",
                "The look roles this item hides while equipped.",
                static definition => definition.Appearance?.HideRoles ?? [],
                static (definition, value) => SetAppearanceHideRoles(definition, value),
                new DefinitionListColumn
                {
                    Name = "Role",
                    DisplayName = "Role",
                    ValueType = typeof(LookLayerRole),
                    Kind = DefinitionFieldKind.Enum,
                    Optional = false,
                    Getter = static row => row,
                    Setter = static (row, value) => value!,
                });
        return builder.Build();
    }

    private static LookTint ParseTint(string? text)
    {
        var hex = (text ?? string.Empty).Trim().TrimStart('#');
        if (hex.Length == 0)
        {
            return LookTint.White;
        }

        return hex.Length == 6 && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? new LookTint((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
            : throw new ArgumentException("A colour is written as #RRGGBB.");
    }

    private static DefinitionListColumn[] RuleColumns()
    {
        static DefinitionListColumn Number(string name, string display) => new()
        {
            Name = name,
            DisplayName = display,
            ValueType = typeof(int),
            Kind = DefinitionFieldKind.Integer,
            Optional = false,
            Minimum = 0,
            DefaultValue = 0,
        };

        static DefinitionListColumn Choice<TEnum>(string name, string display)
            where TEnum : struct, Enum => new()
        {
            Name = name,
            DisplayName = display,
            ValueType = typeof(TEnum),
            Kind = DefinitionFieldKind.Enum,
            Optional = false,
        };

        return
        [
            Choice<BehaviorWhen>("When", "When"),
            Number("Value", "Percent or tiles") with
            {
                VisibleFor = static kind => kind is BehaviorWhen.HealthBelow or BehaviorWhen.TargetWithin
                    or BehaviorWhen.TargetBeyond or BehaviorWhen.AllyHurt or BehaviorWhen.Chance,
            },
            Choice<BehaviorDo>("Do", "Do"),
            Number("Amount", "Tiles or helpers"),
            new DefinitionListColumn
            {
                Name = "Npc",
                DisplayName = "Helper",
                ValueType = typeof(ContentId<NpcDefinition>?),
                Kind = DefinitionFieldKind.Reference,
                ReferenceKind = DefinitionReferenceKind.Definition,
                ReferenceType = typeof(NpcDefinition),
            },
            new DefinitionListColumn
            {
                Name = "Text",
                DisplayName = "Says",
                ValueType = typeof(LocalizationKey),
                Kind = DefinitionFieldKind.LocalizationText,
            },
            new DefinitionListColumn
            {
                Name = "Spell",
                DisplayName = "Spell",
                ValueType = typeof(ContentId<SpellDefinition>?),
                Kind = DefinitionFieldKind.Reference,
                ReferenceKind = DefinitionReferenceKind.Definition,
                ReferenceType = typeof(SpellDefinition),
            },
            Number("CooldownSeconds", "Wait (seconds)"),
        ];
    }

    // The attack of a weapon item, or of an NPC.
    private static void AttackFields<TDefinition>(
        DefinitionFormSchemaBuilder<TDefinition> builder,
        Func<TDefinition, WeaponProfile?> get,
        Func<TDefinition, WeaponProfile?, TDefinition> set)
        where TDefinition : Definition<TDefinition>
    {
        builder
            .Boolean(
                "Weapon", "Has its own attack", "Attack",
                "Turn on for a weapon that reaches or swings differently from the game's combat rules.",
                definition => get(definition) is not null,
                (definition, value) => set(definition, value ? get(definition) ?? new WeaponProfile() : null))
            .Enum(
                "Weapon.Shape", "Shape", "Attack",
                "Arc hits in front, Line thrusts straight, Circle hits all around, Projectile shoots.",
                definition => get(definition)?.Shape ?? WeaponShape.Arc,
                (definition, value) => SetWeapon(definition, get, set, value, WeaponShape.Arc, static (weapon, v) => weapon with
                {
                    Shape = v,
                    ProjectileSpeed = v != WeaponShape.Projectile ? 0 : weapon.ProjectileSpeed > 0 ? weapon.ProjectileSpeed : 384,
                }))
            .Integer(
                "Weapon.RangeTiles", "Reach (tiles)", "Attack",
                "How far the swing or the shot reaches.",
                definition => get(definition)?.RangeTiles ?? 1,
                (definition, value) => SetWeapon(definition, get, set, value, 1, static (weapon, v) => weapon with { RangeTiles = v }),
                minimum: 1)
            .Integer(
                "Weapon.AttackTicks", "Ticks between attacks", "Attack",
                "30 ticks are one second. Zero uses the game rule.",
                definition => get(definition)?.AttackTicks ?? 0,
                (definition, value) => SetWeapon(definition, get, set, value, 0, static (weapon, v) => weapon with { AttackTicks = v }),
                minimum: 0)
            .Integer(
                "Weapon.MaxTargets", "Most targets", "Attack",
                "How many one swing may hit. Zero means no limit.",
                definition => get(definition)?.MaxTargets ?? 0,
                (definition, value) => SetWeapon(definition, get, set, value, 0, static (weapon, v) => weapon with { MaxTargets = v }),
                minimum: 0)
            .Integer(
                "Weapon.DamagePercent", "Damage (percent)", "Attack",
                "The share of the normal damage each hit deals.",
                definition => get(definition)?.DamagePercent ?? 100,
                (definition, value) => SetWeapon(definition, get, set, value, 100, static (weapon, v) => weapon with { DamagePercent = v }),
                minimum: 1)
            .Integer(
                "Weapon.ProjectileSpeed", "Shot speed", "Attack",
                "World units a shot travels each tick (1024 is one tile). Only for Projectile.",
                definition => get(definition)?.ProjectileSpeed ?? 0,
                (definition, value) => SetWeapon(definition, get, set, value, 0, static (weapon, v) => weapon with { ProjectileSpeed = v }),
                minimum: 0)
            .OptionalAsset(
                "Weapon.ProjectileSprite", "Shot picture", "Attack",
                "The picture of the shot. Empty draws a plain arrow shaft.",
                definition => get(definition) is { ProjectileSprite.IsEmpty: false } weapon ? weapon.ProjectileSprite : null,
                (definition, value) => SetWeapon(definition, get, set, value ?? AssetId.Empty, AssetId.Empty, static (weapon, v) => weapon with { ProjectileSprite = v }))
            .OptionalAsset(
                "Weapon.SwingSound", "Attack sound", "Attack",
                "The sound of an attack. Empty uses the swing sound of the game.",
                definition => get(definition) is { SwingSound.IsEmpty: false } weapon ? weapon.SwingSound : null,
                (definition, value) => SetWeapon(definition, get, set, value ?? AssetId.Empty, AssetId.Empty, static (weapon, v) => weapon with { SwingSound = v }))
            .OptionalContent<VisualEffectDefinition>(
                "Weapon.SwingVisual", "Attack effect", "Attack",
                "Plays on the attacker at every attack.",
                definition => get(definition)?.SwingVisual,
                (definition, value) => SetWeapon(definition, get, set, value, null, static (weapon, v) => weapon with { SwingVisual = v }))
            .OptionalContent<VisualEffectDefinition>(
                "Weapon.ProjectileVisual", "Shot effect", "Attack",
                "Trails the shot.",
                definition => get(definition)?.ProjectileVisual,
                (definition, value) => SetWeapon(definition, get, set, value, null, static (weapon, v) => weapon with { ProjectileVisual = v }))
            .OptionalContent<VisualEffectDefinition>(
                "Weapon.ImpactVisual", "Hit effect", "Attack",
                "Plays on whom the attack hits, or where a shot ends.",
                definition => get(definition)?.ImpactVisual,
                (definition, value) => SetWeapon(definition, get, set, value, null, static (weapon, v) => weapon with { ImpactVisual = v }));
    }

    // A field left at its default does not give an attack of its own.
    private static TDefinition SetWeapon<TDefinition, T>(
        TDefinition definition,
        Func<TDefinition, WeaponProfile?> get,
        Func<TDefinition, WeaponProfile?, TDefinition> set,
        T value,
        T unset,
        Func<WeaponProfile, T, WeaponProfile> change) =>
        get(definition) is null && EqualityComparer<T>.Default.Equals(value, unset)
            ? definition
            : set(definition, change(get(definition) ?? new WeaponProfile(), value));

    private static ItemDefinition SetAppearanceLayers(
        ItemDefinition definition,
        ImmutableArray<LookLayer> layers) =>
        layers.IsEmpty && definition.Appearance is null
            ? definition
            : definition with
            {
                Appearance = definition.Appearance is null
                    ? new ItemAppearance { AddLayers = layers }
                    : definition.Appearance with { AddLayers = layers },
            };

    private static ItemDefinition SetAppearanceHideRoles(
        ItemDefinition definition,
        ImmutableArray<LookLayerRole> roles) =>
        roles.IsEmpty && definition.Appearance is null
            ? definition
            : definition with
            {
                Appearance = definition.Appearance is null
                    ? new ItemAppearance { HideRoles = roles }
                    : definition.Appearance with { HideRoles = roles },
            };

    internal static DefinitionFormSchema Npc()
    {
        var builder = new DefinitionFormSchemaBuilder<NpcDefinition>();
        builder
            .Localized(
                "Name", "Name", "General",
                "The NPC name players read when they talk or fight.",
                static definition => definition.Name,
                static (definition, value) => definition with { Name = value ?? default },
                "npc", "name", required: true)
            .Localized(
                "Description", "Description", "General",
                "A short sentence that explains the NPC.",
                static definition => definition.Description,
                static (definition, value) => definition with { Description = value },
                "npc", "description")
            .Localized(
                "Title", "Title", "General",
                "A second line under the name, such as Blacksmith.",
                static definition => definition.Title,
                static (definition, value) => definition with { Title = value },
                "npc", "title")
            .Text(
                "Tint", "Colour", "Appearance",
                "Colours the sprite, written as #RRGGBB. Empty keeps the picture as it is.",
                static definition => definition.Tint == LookTint.White
                    ? string.Empty
                    : FormattableString.Invariant($"#{definition.Tint.R:X2}{definition.Tint.G:X2}{definition.Tint.B:X2}"),
                static (definition, value) => definition with { Tint = ParseTint(value) })
            .Text(
                "Faction", "Faction", "Behavior",
                "The side the NPC is on, such as town or beasts.",
                static definition => definition.Faction,
                static (definition, value) => definition with { Faction = value?.Trim() ?? string.Empty })
            .Text(
                "Enemies", "Attacks factions", "Behavior",
                "NPCs of these factions are attacked on sight. Separate with commas.",
                static definition => string.Join(", ", definition.Enemies),
                static (definition, value) => definition with
                {
                    Enemies = [.. (value ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
                })
            .Boolean(
                "Unattackable", "Cannot be attacked", "Behavior",
                "No attack or spell can harm this NPC.",
                static definition => definition.Unattackable,
                static (definition, value) => definition with { Unattackable = value })
            .Boolean(
                "Boss", "Boss", "Behavior",
                "Players see a large health bar with the phase, one phase for each 'health below' rule, and everyone who helped kill it gets loot of their own.",
                static definition => definition.Boss,
                static (definition, value) => definition with { Boss = value })
            .Boolean(
                "LootEveryKill", "Boss pays on every kill", "Behavior",
                "Off, each player gets a boss's loot once per real day. Only for bosses.",
                static definition => definition.LootEveryKill,
                static (definition, value) => definition with { LootEveryKill = value })
            .Integer(
                "LeashTiles", "Gives up after (tiles)", "Behavior",
                "Led this far from where it appeared, it walks back and heals. Zero never does.",
                static definition => definition.LeashTiles,
                static (definition, value) => definition with { LeashTiles = value },
                minimum: 0)
            .Enum(
                "StartFrom", "Start from", "Rules",
                "Replaces the rules with a ready list you can then change.",
                static _ => BehaviorPreset.Keep,
                static (definition, value) => value == BehaviorPreset.Keep
                    ? definition
                    : definition with { Rules = BehaviorRules.Preset(value) })
            .List(
                "Rules", "Rules", "Rules",
                "Read from the top; the first that fits wins. Empty uses the behavior above.",
                static definition => definition.Rules,
                static (definition, value) => definition with { Rules = value },
                RuleColumns())
            .OptionalContent<NpcDefinition>(
                "RareVersion", "Rare version", "Variation",
                "A stronger NPC that sometimes appears in this one's place.",
                static definition => definition.RareVersion,
                static (definition, value) => definition with { RareVersion = value })
            .Integer(
                "RareChancePerMille", "Rare chance ‰", "Variation",
                "Out of a thousand appearances, how many are the rare version.",
                static definition => definition.RareChancePerMille,
                static (definition, value) => definition with { RareChancePerMille = value },
                minimum: 0, maximum: 1000)
            .Asset(
                "Sprite", "Sprite", "Appearance",
                "The sprite drawn for the NPC.",
                static definition => definition.Sprite,
                static (definition, value) => definition with { Sprite = value })
            .Enum(
                "Behavior", "Behavior", "Behavior",
                "The decision policy the NPC follows.",
                static definition => definition.Behavior,
                static (definition, value) => definition with { Behavior = value })
            .Integer(
                "Stats.Strength", "Strength", "Stats",
                "The attribute used for physical attacks.",
                static definition => definition.Stats.Strength,
                static (definition, value) => definition with
                {
                    Stats = definition.Stats with { Strength = value },
                })
            .Integer(
                "Stats.Endurance", "Endurance", "Stats",
                "The attribute used for physical resilience.",
                static definition => definition.Stats.Endurance,
                static (definition, value) => definition with
                {
                    Stats = definition.Stats with { Endurance = value },
                })
            .Integer(
                "Stats.Intelligence", "Intelligence", "Stats",
                "The attribute used for magic power.",
                static definition => definition.Stats.Intelligence,
                static (definition, value) => definition with
                {
                    Stats = definition.Stats with { Intelligence = value },
                })
            .Integer(
                "Stats.Agility", "Agility", "Stats",
                "The attribute used for speed and precision.",
                static definition => definition.Stats.Agility,
                static (definition, value) => definition with
                {
                    Stats = definition.Stats with { Agility = value },
                })
            .Integer(
                "Stats.Will", "Will", "Stats",
                "The attribute used for magical defense.",
                static definition => definition.Stats.Will,
                static (definition, value) => definition with
                {
                    Stats = definition.Stats with { Will = value },
                })
            .Integer(
                "Vitals.Hp", "HP", "Vitals",
                "The initial hit points.",
                static definition => definition.Vitals.Hp,
                static (definition, value) => definition with
                {
                    Vitals = definition.Vitals with { Hp = value },
                })
            .Integer(
                "Vitals.Mp", "MP", "Vitals",
                "The initial magic points.",
                static definition => definition.Vitals.Mp,
                static (definition, value) => definition with
                {
                    Vitals = definition.Vitals with { Mp = value },
                })
            .Integer(
                "Vitals.MaxHp", "Max HP", "Vitals",
                "The maximum hit points.",
                static definition => definition.Vitals.MaxHp,
                static (definition, value) => definition with
                {
                    Vitals = definition.Vitals with { MaxHp = value },
                },
                minimum: 0)
            .Integer(
                "Vitals.MaxMp", "Max MP", "Vitals",
                "The maximum magic points.",
                static definition => definition.Vitals.MaxMp,
                static (definition, value) => definition with
                {
                    Vitals = definition.Vitals with { MaxMp = value },
                },
                minimum: 0)
            .Integer(
                "AggroRangeTiles", "Aggro range (tiles)", "Behavior",
                "The distance at which the NPC notices a character.",
                static definition => definition.AggroRangeTiles,
                static (definition, value) => definition with { AggroRangeTiles = value },
                minimum: 0)
            .Integer(
                "MovementSpeed", "Movement speed", "Behavior",
                "The movement speed in world units per tick.",
                static definition => definition.MovementSpeed,
                static (definition, value) => definition with { MovementSpeed = value },
                minimum: 1)
            .Long(
                "ExperienceReward", "Experience reward", "Rewards",
                "The experience granted when the NPC is defeated.",
                static definition => definition.ExperienceReward,
                static (definition, value) => definition with { ExperienceReward = value },
                minimum: 0)
            .Integer(
                "Level", "Level", "Rewards",
                "Used when experience scales with the level difference to the player.",
                static definition => definition.Level,
                static (definition, value) => definition with { Level = value },
                minimum: 1)
            .Localized(
                "Dialogue", "What the NPC says", "Dialogue",
                "The plain line the NPC says when it has no conversation.",
                static definition => definition.Dialogue,
                static (definition, value) => definition with { Dialogue = value },
                "npc", "dialogue")
            .OptionalContent<DialogueDefinition>(
                "Conversation", "Conversation", "Dialogue",
                "The dialogue tree the NPC holds when talked to; it replaces the plain line.",
                static definition => definition.Conversation,
                static (definition, value) => definition with { Conversation = value })
            .OptionalContent<ShopDefinition>(
                "Shop", "Shop", "Rewards",
                "The shop the NPC opens when talked to.",
                static definition => definition.Shop,
                static (definition, value) => definition with { Shop = value })
            .Integer(
                "RespawnSeconds", "Respawn seconds", "Behavior",
                "The delay before a defeated NPC appears again.",
                static definition => definition.RespawnSeconds,
                static (definition, value) => definition with { RespawnSeconds = value },
                minimum: 0)
            .List(
                "Drops", "Loot", "Rewards",
                "The independently rolled loot table of the NPC.",
                static definition => definition.Drops,
                static (definition, value) => definition with { Drops = value },
                new DefinitionListColumn
                {
                    Name = "Item",
                    DisplayName = "Item",
                    ValueType = typeof(ContentId<ItemDefinition>),
                    Kind = DefinitionFieldKind.Reference,
                    ReferenceKind = DefinitionReferenceKind.Item,
                    ReferenceType = typeof(ItemDefinition),
                    Optional = false,
                },
                new DefinitionListColumn
                {
                    Name = "ChancePerMille",
                    DisplayName = "Chance ‰",
                    ValueType = typeof(int),
                    Kind = DefinitionFieldKind.Integer,
                    Optional = false,
                    Minimum = 0,
                    Maximum = 1000,
                    DefaultValue = 1000,
                },
                new DefinitionListColumn
                {
                    Name = "MinAmount",
                    DisplayName = "Min",
                    ValueType = typeof(int),
                    Kind = DefinitionFieldKind.Integer,
                    Optional = false,
                    Minimum = 1,
                    DefaultValue = 1,
                },
                new DefinitionListColumn
                {
                    Name = "MaxAmount",
                    DisplayName = "Max",
                    ValueType = typeof(int),
                    Kind = DefinitionFieldKind.Integer,
                    Optional = false,
                    Minimum = 1,
                    DefaultValue = 1,
                })
            .Custom(DefinitionFormSchema.Auto(typeof(NpcDefinition)).Fields.Single(static field => field.Name == "LootTables") with
            {
                DisplayName = "Loot tables",
                Category = "Rewards",
                Description = "Shared loot tables rolled when this NPC dies.",
            })
            .Custom(DefinitionFormSchema.Auto(typeof(NpcDefinition)).Fields.Single(static field => field.Name == "Spells") with
            {
                DisplayName = "Spells",
                Category = "Behavior",
                Description = "Spells the NPC casts in a fight, tried in this order.",
            });
        AttackFields(builder, static npc => npc.Weapon, static (npc, weapon) => npc with { Weapon = weapon });
        return builder.Build();
    }

    internal static DefinitionFormSchema Shop()
    {
        var builder = new DefinitionFormSchemaBuilder<ShopDefinition>();
        builder
            .Localized(
                "Name", "Name", "General",
                "The shop name players read when they open it.",
                static definition => definition.Name,
                static (definition, value) => definition with { Name = value ?? default },
                "shop", "name", required: true)
            .Localized(
                "Description", "Description", "General",
                "A short sentence about what the shop sells.",
                static definition => definition.Description,
                static (definition, value) => definition with { Description = value },
                "shop", "description")
            .List(
                "Items", "Stock", "Stock",
                "The items the shop trades.",
                static definition => definition.Items,
                static (definition, value) => definition with { Items = value },
                new DefinitionListColumn
                {
                    Name = "Item",
                    DisplayName = "Item",
                    ValueType = typeof(ContentId<ItemDefinition>),
                    Kind = DefinitionFieldKind.Reference,
                    ReferenceKind = DefinitionReferenceKind.Item,
                    ReferenceType = typeof(ItemDefinition),
                    Optional = false,
                },
                new DefinitionListColumn
                {
                    Name = "BuyPrice",
                    DisplayName = "Buy price",
                    ValueType = typeof(int),
                    Kind = DefinitionFieldKind.Integer,
                    Optional = false,
                    Minimum = 0,
                    DefaultValue = 10,
                },
                new DefinitionListColumn
                {
                    Name = "SellPrice",
                    DisplayName = "Sell price",
                    ValueType = typeof(int),
                    Kind = DefinitionFieldKind.Integer,
                    Optional = false,
                    Minimum = 0,
                    DefaultValue = 5,
                })
            .Custom(RuleLists.ConditionField<ShopDefinition>(
                "EntryConditions", "Can be opened only when", "Access",
                "Every condition must hold to open this shop.",
                static shop => shop.EntryConditions,
                static (shop, conditions) => shop with { EntryConditions = conditions }))
            .Custom(RuleLists.ConditionField<ShopDefinition>(
                "BuyConditions", "Can buy only when", "Access",
                "Every condition must hold to buy an item from this shop.",
                static shop => shop.BuyConditions,
                static (shop, conditions) => shop with { BuyConditions = conditions }));
        return builder.Build();
    }

    internal static DefinitionFormSchema Quest()
    {
        var builder = new DefinitionFormSchemaBuilder<QuestDefinition>();
        builder
            .Localized(
                "Name", "Name", "General",
                "The quest name players read in their quest log.",
                static definition => definition.Name,
                static (definition, value) => definition with { Name = value ?? default },
                "quest", "name", required: true)
            .Localized(
                "Description", "Description", "General",
                "A short sentence that explains the goal of the quest.",
                static definition => definition.Description,
                static (definition, value) => definition with { Description = value },
                "quest", "description")
            .Integer(
                "MinLevel", "Minimum level", "Requirements",
                "The lowest level that may accept the quest.",
                static definition => definition.MinLevel,
                static (definition, value) => definition with { MinLevel = value },
                minimum: 0)
            .OptionalContent<QuestDefinition>(
                "Requires", "Requires quest", "Requirements",
                "A quest that must be handed in before this one can be accepted.",
                static definition => definition.Requires,
                static (definition, value) => definition with { Requires = value })
            .Custom(RuleLists.ConditionField<QuestDefinition>(
                "StartConditions", "Can be started only when", "Requirements",
                "Every condition must hold to accept this quest.",
                static quest => quest.StartConditions,
                static (quest, conditions) => quest with { StartConditions = conditions }))
            .Custom(RuleLists.ConditionField<QuestDefinition>(
                "CompleteConditions", "Can be handed in only when", "Requirements",
                "Every condition must hold to finish and hand in this quest.",
                static quest => quest.CompleteConditions,
                static (quest, conditions) => quest with { CompleteConditions = conditions }))
            .Enum(
                "Repeat", "Can be done again", "Requirements",
                "Never, as soon as it is handed in, or once a day (the day turns at midnight UTC).",
                static quest => quest.Repeat,
                static (quest, value) => quest with { Repeat = value })
            .List(
                "Objectives", "Objectives", "Objectives",
                "Everything that must be met before the quest can be handed in.",
                static definition => definition.Objectives,
                static (definition, value) => definition with { Objectives = value },
                new DefinitionListColumn
                {
                    Name = "Kill",
                    DisplayName = "Defeat NPC",
                    ValueType = typeof(ContentId<NpcDefinition>?),
                    Kind = DefinitionFieldKind.Reference,
                    ReferenceKind = DefinitionReferenceKind.Npc,
                    ReferenceType = typeof(NpcDefinition),
                    Optional = true,
                },
                new DefinitionListColumn
                {
                    Name = "Item",
                    DisplayName = "Bring item",
                    ValueType = typeof(ContentId<ItemDefinition>?),
                    Kind = DefinitionFieldKind.Reference,
                    ReferenceKind = DefinitionReferenceKind.Item,
                    ReferenceType = typeof(ItemDefinition),
                    Optional = true,
                },
                new DefinitionListColumn
                {
                    Name = "Count",
                    DisplayName = "Count",
                    ValueType = typeof(int),
                    Kind = DefinitionFieldKind.Integer,
                    Optional = false,
                    Minimum = 1,
                    DefaultValue = 1,
                },
                new DefinitionListColumn
                {
                    Name = "Talk",
                    DisplayName = "Talk to NPC",
                    ValueType = typeof(ContentId<NpcDefinition>?),
                    Kind = DefinitionFieldKind.Reference,
                    ReferenceKind = DefinitionReferenceKind.Npc,
                    ReferenceType = typeof(NpcDefinition),
                    Optional = true,
                },
                new DefinitionListColumn
                {
                    Name = "Reach",
                    DisplayName = "Go to map",
                    ValueType = typeof(MapId?),
                    Kind = DefinitionFieldKind.Reference,
                    ReferenceKind = DefinitionReferenceKind.Map,
                    Optional = true,
                },
                new DefinitionListColumn
                {
                    Name = "Variable",
                    DisplayName = "Or a variable reaches the count",
                    ValueType = typeof(string),
                },
                // Never shown: the key of the goal text travels with its row when goals move or are removed.
                new DefinitionListColumn
                {
                    Name = "LabelKey",
                    DisplayName = "LabelKey",
                    Kind = DefinitionFieldKind.Carried,
                    ValueType = typeof(LocalizationKey),
                    DefaultValue = LocalizationKey.Empty,
                    VisibleFor = static _ => false,
                    Getter = static row => ((QuestObjective)row).Label,
                    Setter = static (row, key) => (QuestObjective)row with
                    {
                        Label = key is LocalizationKey kept ? kept : LocalizationKey.Empty,
                    },
                },
                new DefinitionListColumn
                {
                    Name = "Label",
                    DisplayName = "Goal text (optional)",
                    ValueType = typeof(LocalizationKey),
                    Kind = DefinitionFieldKind.LocalizationText,
                })
            .Integer(
                "Experience", "Experience", "Rewards",
                "The experience paid when the quest is handed in.",
                static definition => definition.Experience,
                static (definition, value) => definition with { Experience = value },
                minimum: 0)
            .List(
                "Rewards", "Rewards", "Rewards",
                "The items paid when the quest is handed in.",
                static definition => definition.Rewards,
                static (definition, value) => definition with { Rewards = value },
                new DefinitionListColumn
                {
                    Name = "Item",
                    DisplayName = "Item",
                    ValueType = typeof(ContentId<ItemDefinition>),
                    Kind = DefinitionFieldKind.Reference,
                    ReferenceKind = DefinitionReferenceKind.Item,
                    ReferenceType = typeof(ItemDefinition),
                    Optional = false,
                },
                new DefinitionListColumn
                {
                    Name = "Amount",
                    DisplayName = "Amount",
                    ValueType = typeof(int),
                    Kind = DefinitionFieldKind.Integer,
                    Optional = false,
                    Minimum = 1,
                    DefaultValue = 1,
                });
        return builder.Build();
    }

    internal static DefinitionFormSchema Variable()
    {
        var builder = new DefinitionFormSchemaBuilder<VariableDefinition>();
        builder
            .Localized(
                "Name", "Name", "General",
                "Human-readable display name for this variable or switch.",
                static definition => definition.Name,
                static (definition, value) => definition with { Name = value ?? default },
                "variable", "name", required: true)
            .Localized(
                "Description", "Description", "General",
                "Optional note explaining what this variable tracks.",
                static definition => definition.Description,
                static (definition, value) => definition with { Description = value },
                "variable", "description")
            .Text(
                "Key", "Key", "General",
                "Stable lowercase key used in conditions, effects, and formulas (e.g. var.chest_opened or world.town_logs).",
                static definition => definition.Key,
                static (definition, value) => definition with { Key = value },
                required: true)
            .Text(
                "Folder", "Folder", "General",
                "Optional folder path to group related variables in the editor.",
                static definition => definition.Folder ?? string.Empty,
                static (definition, value) => definition with { Folder = string.IsNullOrWhiteSpace(value) ? null : value.Trim() })
            .Enum(
                "Kind", "Type", "Storage",
                "Whether this variable stores a switch (on/off), a whole number, or short text.",
                static definition => definition.Kind,
                static (definition, value) => definition with { Kind = value })
            .Enum(
                "Scope", "Owner scope", "Storage",
                "Who owns the variable's value (character, world, account, party, guild, map copy, or event).",
                static definition => definition.Scope,
                static (definition, value) => definition with { Scope = value })
            .Enum(
                "Lifetime", "Lifetime", "Storage",
                "How long the value lasts before resetting to its default.",
                static definition => definition.Lifetime,
                static (definition, value) => definition with { Lifetime = value })
            .Boolean(
                "DefaultSwitch", "Default switch", "Defaults",
                "Starting value when Type is Switch.",
                static definition => definition.DefaultSwitch,
                static (definition, value) => definition with { DefaultSwitch = value })
            .Integer(
                "DefaultNumber", "Default number", "Defaults",
                "Starting value when Type is Number.",
                static definition => (int)Math.Clamp(definition.DefaultNumber, int.MinValue, int.MaxValue),
                static (definition, value) => definition with { DefaultNumber = value })
            .Text(
                "DefaultText", "Default text", "Defaults",
                "Starting value when Type is Text.",
                static definition => definition.DefaultText,
                static (definition, value) => definition with { DefaultText = value ?? string.Empty })
            .Boolean(
                "ClientVisible", "Visible to player client", "Visibility",
                "Off by default so internal flags never leak. Enable only when the UI should display this variable.",
                static definition => definition.ClientVisible,
                static (definition, value) => definition with { ClientVisible = value })
            .Boolean(
                "TrackLeaderboard", "Track leaderboard", "Visibility",
                "Keep the highest values of this character number variable on a leaderboard.",
                static definition => definition.TrackLeaderboard,
                static (definition, value) => definition with { TrackLeaderboard = value });
        return builder.Build();
    }

    internal static DefinitionFormSchema VisualEffect()
    {
        var builder = new DefinitionFormSchemaBuilder<VisualEffectDefinition>();
        builder
            .Localized(
                "Name", "Name", "General",
                "The name of the effect, shown only in the editor.",
                static definition => definition.Name,
                static (definition, value) => definition with { Name = value ?? default },
                "effect", "name", required: true)
            .Enum(
                "Priority", "Priority", "General",
                "When too many effects play at once, low ones lose their particles and make room first.",
                static definition => definition.Priority,
                static (definition, value) => definition with { Priority = value })
            .Enum(
                "Moment", "Also plays on", "General",
                "Something that happens in every game and starts this effect without it being chosen anywhere.",
                static definition => definition.Moment,
                static (definition, value) => definition with { Moment = value })
            .Integer(
                "HitStopMs", "Hit stop (ms)", "Hit",
                "The two characters freeze this long when it hits. Only the picture stops.",
                static definition => definition.HitStopMs,
                static (definition, value) => definition with { HitStopMs = value },
                minimum: 0, maximum: VisualEffectDefinition.MaxHitStopMs)
            .Integer(
                "PushPixels", "Push (pixels)", "Hit",
                "How far the character hit is knocked back in the picture.",
                static definition => definition.PushPixels,
                static (definition, value) => definition with { PushPixels = value },
                minimum: 0, maximum: VisualEffectDefinition.MaxPushPixels)
            .Integer(
                "VictimFlashMs", "Character flashes (ms)", "Hit",
                "The character it happens to flashes white this long.",
                static definition => definition.VictimFlashMs,
                static (definition, value) => definition with { VictimFlashMs = value },
                minimum: 0, maximum: VisualEffectDefinition.MaxVictimFlashMs)
            .List(
                "Pictures", "Pictures", "Pictures",
                "Animated pictures. One image holds the frames in a grid, played left to right, then top to bottom.",
                static definition => definition.Pictures,
                static (definition, value) => definition with { Pictures = value },
                PictureColumns())
            .List(
                "Particles", "Particles", "Particles",
                "Groups of small pieces such as sparks or dust. Sizes are in art pixels, times in thousandths of a second.",
                static definition => definition.Particles,
                static (definition, value) => definition with { Particles = value },
                ParticleColumns())
            .Integer(
                "LightRadius", "Light radius (tiles, 0 none)", "Light",
                "A light around the character. It can only be seen in the dark.",
                static definition => definition.LightRadius,
                static (definition, value) => definition with { LightRadius = value },
                minimum: 0, maximum: VisualEffectDefinition.MaxLightRadius)
            .Text(
                "LightColor", "Light colour", "Light",
                "The colour of the light, such as #ffa852.",
                static definition => LookFormFields.FormatTint(definition.LightColor),
                static (definition, value) => definition with { LightColor = LookFormFields.ParseTint(value) ?? definition.LightColor })
            .Integer(
                "LightStartMs", "Light starts (ms)", "Light",
                "How long after the effect starts the light comes on.",
                static definition => definition.LightStartMs,
                static (definition, value) => definition with { LightStartMs = value },
                minimum: 0, maximum: VisualEffectParticles.MaxStartMs)
            .Integer(
                "LightMs", "Light lasts (ms)", "Light",
                "How long the light stays before it starts to fade. It always fades in and out, so it cannot blink.",
                static definition => definition.LightMs,
                static (definition, value) => definition with { LightMs = value },
                minimum: 0, maximum: VisualEffectDefinition.MaxPulseMs)
            .Boolean(
                "LightFlickers", "Light flickers", "Light",
                "Whether the light moves like fire.",
                static definition => definition.LightFlickers,
                static (definition, value) => definition with { LightFlickers = value })
            .Integer(
                "ShakePixels", "Screen shake (pixels, 0 none)", "Screen",
                "Shakes the screen of the player the effect happens to. Players can switch it off.",
                static definition => definition.ShakePixels,
                static (definition, value) => definition with { ShakePixels = value },
                minimum: 0, maximum: VisualEffectDefinition.MaxShakePixels)
            .Integer(
                "ShakeMs", "Shake lasts (ms)", "Screen",
                "How long the shake takes to die down.",
                static definition => definition.ShakeMs,
                static (definition, value) => definition with { ShakeMs = value },
                minimum: 50, maximum: 1_000)
            .Integer(
                "FlashOpacity", "Screen flash (%, 0 none)", "Screen",
                "Flashes the screen of the player the effect happens to, 5 to 60. Flashes are kept apart for safety.",
                static definition => definition.FlashOpacity,
                static (definition, value) => definition with { FlashOpacity = value },
                minimum: 0, maximum: VisualEffectDefinition.MaxFlashOpacity)
            .Text(
                "FlashColor", "Flash colour", "Screen",
                "The colour of the flash, such as #ffffff.",
                static definition => LookFormFields.FormatTint(definition.FlashColor),
                static (definition, value) => definition with { FlashColor = LookFormFields.ParseTint(value) ?? definition.FlashColor })
            .Integer(
                "FlashMs", "Flash lasts (ms)", "Screen",
                "How long the flash takes to fade.",
                static definition => definition.FlashMs,
                static (definition, value) => definition with { FlashMs = value },
                minimum: 80, maximum: 1_000)
            .OptionalAsset(
                "Sound", "Sound", "Sound",
                "A sound that plays once with the effect.",
                static definition => definition.Sound,
                static (definition, value) => definition with { Sound = value })
            .Integer(
                "SoundDelayMs", "Sound delay (ms)", "Sound",
                "How long after the effect starts the sound plays.",
                static definition => definition.SoundDelayMs,
                static (definition, value) => definition with { SoundDelayMs = value },
                minimum: 0, maximum: VisualEffectParticles.MaxStartMs);
        return builder.Build();
    }

    private static DefinitionListColumn Number(
        string name, string display, int minimum, int maximum, int start) => new()
    {
        Name = name,
        DisplayName = display,
        ValueType = typeof(int),
        Kind = DefinitionFieldKind.Integer,
        Optional = false,
        Minimum = minimum,
        Maximum = maximum,
        DefaultValue = start,
    };

    private static DefinitionListColumn Colour(string name, string display, LookTint start, Func<object, LookTint> get, Func<object, LookTint, object> set) => new()
    {
        Name = name,
        DisplayName = display,
        ValueType = typeof(string),
        Kind = DefinitionFieldKind.Text,
        DefaultValue = LookFormFields.FormatTint(start),
        Getter = row => LookFormFields.FormatTint(get(row)),
        Setter = (row, value) => set(row, LookFormFields.ParseTint(value as string) ?? start),
    };

    private static DefinitionListColumn Flag(string name, string display, bool start) => new()
    {
        Name = name,
        DisplayName = display,
        ValueType = typeof(bool),
        Kind = DefinitionFieldKind.Boolean,
        Optional = false,
        DefaultValue = start,
    };

    private static DefinitionListColumn Depth() => new()
    {
        Name = "Depth",
        DisplayName = "Layer",
        ValueType = typeof(VisualEffectDepth),
        Kind = DefinitionFieldKind.Enum,
        Optional = false,
        DefaultValue = VisualEffectDepth.Front,
    };

    private static DefinitionListColumn[] PictureColumns()
    {
        var defaults = new VisualEffectPicture();
        var far = VisualEffectParticles.MaxDistance;
        return
        [
            new DefinitionListColumn
            {
                Name = "Picture",
                DisplayName = "Image with the frames",
                ValueType = typeof(AssetId),
                Kind = DefinitionFieldKind.Reference,
                ReferenceKind = DefinitionReferenceKind.Asset,
                Optional = false,
                // Many fields: each row is a card instead of one long line.
                VisibleFor = static _ => true,
            },
            Number("Columns", "Frames across", 1, VisualEffectPicture.MaxGrid, defaults.Columns),
            Number("Rows", "Frames down", 1, VisualEffectPicture.MaxGrid, defaults.Rows),
            Number("FrameMs", "Each frame (ms)", VisualEffectPicture.MinFrameMs, VisualEffectPicture.MaxFrameMs, defaults.FrameMs),
            Number("StartMs", "Start (ms)", 0, VisualEffectParticles.MaxStartMs, defaults.StartMs),
            Number("DurationMs", "Stays (ms, 0 plays once)", 0, VisualEffectPicture.MaxDurationMs, defaults.DurationMs),
            new DefinitionListColumn
            {
                Name = "Anchor",
                DisplayName = "Where",
                ValueType = typeof(VisualEffectAnchor),
                Kind = DefinitionFieldKind.Enum,
                Optional = false,
                DefaultValue = defaults.Anchor,
            },
            Number("OffsetX", "Right", -far, far, defaults.OffsetX),
            Number("OffsetY", "Down", -far, far, defaults.OffsetY),
            Number("ScalePercent", "Size (%)", VisualEffectPicture.MinScalePercent, VisualEffectPicture.MaxScalePercent, defaults.ScalePercent),
            Colour("Tint", "Colour", defaults.Tint, static p => ((VisualEffectPicture)p).Tint, static (p, c) => (VisualEffectPicture)p with { Tint = c }),
            Flag("Additive", "Glows over (additive)", false),
            Depth(),
            Flag("GlowsInDark", "Bright at night", false),
            Flag("Follows", "Moves with character", defaults.Follows),
            Flag("Turns", "Turns with character (draw it facing right)", false),
        ];
    }

    private static DefinitionListColumn[] ParticleColumns()
    {
        var defaults = new VisualEffectParticles();
        var far = VisualEffectParticles.MaxDistance;
        var fast = VisualEffectParticles.MaxSpeed;
        return
        [
            new DefinitionListColumn
            {
                Name = "Anchor",
                DisplayName = "Where",
                ValueType = typeof(VisualEffectAnchor),
                Kind = DefinitionFieldKind.Enum,
                Optional = false,
                DefaultValue = defaults.Anchor,
                // Many fields: each row is a card instead of one long line.
                VisibleFor = static _ => true,
            },
            Number("Count", "How many", 1, VisualEffectParticles.MaxCount, defaults.Count),
            Number("LifeMs", "Each lives (ms)", VisualEffectParticles.MinLifeMs, VisualEffectParticles.MaxLifeMs, defaults.LifeMs),
            Number("Speed", "Speed", 0, fast, defaults.Speed),
            Number("Direction", "Direction (0 right, 90 down)", 0, 359, defaults.Direction),
            Number("Spread", "Spread (360 all ways)", 0, 360, defaults.Spread),
            Number("Gravity", "Gravity (negative rises)", -fast, fast, defaults.Gravity),
            Number("SizeStart", "Size", 1, VisualEffectParticles.MaxSize, defaults.SizeStart),
            Number("SizeEnd", "Size at end", 1, VisualEffectParticles.MaxSize, defaults.SizeEnd),
            Colour("ColorStart", "Colour", defaults.ColorStart, static g => ((VisualEffectParticles)g).ColorStart, static (g, c) => (VisualEffectParticles)g with { ColorStart = c }),
            Colour("ColorEnd", "Colour at end", defaults.ColorEnd, static g => ((VisualEffectParticles)g).ColorEnd, static (g, c) => (VisualEffectParticles)g with { ColorEnd = c }),
            Number("AreaRadius", "Start area", 0, far, defaults.AreaRadius),
            Number("OffsetX", "Right", -far, far, defaults.OffsetX),
            Number("OffsetY", "Down", -far, far, defaults.OffsetY),
            Number("StartMs", "Start (ms)", 0, VisualEffectParticles.MaxStartMs, defaults.StartMs),
            Number("EmitMs", "Keeps coming (ms)", 0, VisualEffectParticles.MaxEmitMs, defaults.EmitMs),
            Flag("Follows", "Moves with character", false),
            Flag("Turns", "Turns with character (set it for facing right)", false),
            Flag("Additive", "Glows over (additive)", false),
            Depth(),
            Flag("GlowsInDark", "Bright at night", false),
            new DefinitionListColumn
            {
                Name = "Picture",
                DisplayName = "Picture (empty: square)",
                ValueType = typeof(AssetId?),
                Kind = DefinitionFieldKind.Reference,
                ReferenceKind = DefinitionReferenceKind.Asset,
                Optional = true,
            },
        ];
    }

    internal static DefinitionFormSchema LootTable()
    {
        var builder = new DefinitionFormSchemaBuilder<LootTableDefinition>();
        builder
            .Localized(
                "Name", "Name", "General",
                "The name of the table, shown only in the editor.",
                static definition => definition.Name,
                static (definition, value) => definition with { Name = value ?? default },
                "loot", "name", required: true)
            .Integer(
                "Rolls", "Picks", "General",
                "How many times one entry is picked from those that have a weight.",
                static definition => definition.Rolls,
                static (definition, value) => definition with { Rolls = value },
                minimum: 0)
            .Custom(DefinitionFormSchema.Auto(typeof(LootTableDefinition)).Fields.Single(static field => field.Name == "NoRepeats") with
            {
                DisplayName = "No repeats",
                Category = "General",
                Description = "One use never picks the same weighted entry twice.",
            })
            .List(
                "Entries", "Entries", "Entries",
                "An entry with a weight is one choice among the picks. Without a weight it rolls on its own with its chance. No item and no table means nothing.",
                static definition => definition.Entries,
                static (definition, value) => definition with { Entries = value },
                new DefinitionListColumn
                {
                    Name = "Item",
                    DisplayName = "Item",
                    ValueType = typeof(ContentId<ItemDefinition>?),
                    Kind = DefinitionFieldKind.Reference,
                    ReferenceKind = DefinitionReferenceKind.Item,
                    ReferenceType = typeof(ItemDefinition),
                },
                new DefinitionListColumn
                {
                    Name = "Table",
                    DisplayName = "Or table",
                    ValueType = typeof(ContentId<LootTableDefinition>?),
                    Kind = DefinitionFieldKind.Reference,
                    ReferenceKind = DefinitionReferenceKind.Definition,
                    ReferenceType = typeof(LootTableDefinition),
                },
                LootNumber("Weight", "Weight", 0, 0),
                LootNumber("ChancePerMille", "Chance ‰", 0, 1000),
                LootNumber("MinAmount", "Min", 1, 1),
                LootNumber("MaxAmount", "Max", 1, 1),
                RuleLists.Conditions<LootTableEntry>(
                    "Conditions", "Only when",
                    static entry => entry.Conditions,
                    static (entry, value) => entry with { Conditions = value }));
        return builder.Build();
    }

    private static DefinitionListColumn LootNumber(string name, string display, int minimum, int start) => new()
    {
        Name = name,
        DisplayName = display,
        ValueType = typeof(int),
        Kind = DefinitionFieldKind.Integer,
        Optional = false,
        Minimum = minimum,
        DefaultValue = start,
    };

    internal static DefinitionFormSchema Spell()
    {
        var builder = new DefinitionFormSchemaBuilder<SpellDefinition>();
        var classes = DefinitionFormSchema.Auto(typeof(SpellDefinition)).Fields
            .Single(static field => field.Name == "Classes");
        builder
            .Localized(
                "Name", "Name", "General",
                "The name players read in the spell book and on the hotbar.",
                static definition => definition.Name,
                static (definition, value) => definition with { Name = value ?? default },
                "spell", "name", required: true)
            .Localized(
                "Description", "Description", "General",
                "A sentence that says what the spell does.",
                static definition => definition.Description,
                static (definition, value) => definition with { Description = value },
                "spell", "description")
            .Text(
                "Key", "Key", "General",
                "Stable lowercase name used by the learn_spell effect, scripts and saves (e.g. firebolt).",
                static definition => definition.Key,
                static (definition, value) => definition with { Key = value },
                required: true)
            .Asset(
                "Icon", "Icon", "General",
                "The picture in the spell book and on the hotbar.",
                static definition => definition.Icon,
                static (definition, value) => definition with { Icon = value })
            .Text(
                "School", "School", "General",
                "Optional group name, such as fire or holy.",
                static definition => definition.School,
                static (definition, value) => definition with { School = value?.Trim() ?? string.Empty })
            .Enum(
                "Target", "Aimed at", "Targeting",
                "Self, a chosen enemy, a chosen ally, or the direction the caster faces.",
                static definition => definition.Target,
                static (definition, value) => definition with { Target = value })
            .Integer(
                "RangeTiles", "Range (tiles)", "Targeting",
                "How far the target may be. Zero centres the area on the caster.",
                static definition => definition.RangeTiles,
                static (definition, value) => definition with { RangeTiles = Math.Clamp(value, 0, SpellDefinition.MaxTiles) },
                minimum: 0, maximum: SpellDefinition.MaxTiles)
            .Integer(
                "RadiusTiles", "Area radius (tiles)", "Targeting",
                "Zero affects one target; more affects everyone around the point of impact.",
                static definition => definition.RadiusTiles,
                static (definition, value) => definition with { RadiusTiles = Math.Clamp(value, 0, SpellDefinition.MaxTiles) },
                minimum: 0, maximum: SpellDefinition.MaxTiles)
            .Integer(
                "MaxTargets", "Most targets", "Targeting",
                "The most characters one cast affects. Zero means no limit.",
                static definition => definition.MaxTargets,
                static (definition, value) => definition with { MaxTargets = Math.Max(0, value) },
                minimum: 0)
            .Integer(
                "ManaCost", "Mana cost", "Cost",
                "Mana spent when the spell goes off.",
                static definition => definition.ManaCost,
                static (definition, value) => definition with { ManaCost = Math.Max(0, value) },
                minimum: 0)
            .Integer(
                "HealthCost", "Health cost", "Cost",
                "Health spent when the spell goes off.",
                static definition => definition.HealthCost,
                static (definition, value) => definition with { HealthCost = Math.Max(0, value) },
                minimum: 0)
            .OptionalContent<ItemDefinition>(
                "CostItem", "Item cost", "Cost",
                "An item a player spends on each cast.",
                static definition => definition.CostItem,
                static (definition, value) => definition with { CostItem = value })
            .Integer(
                "CostItemCount", "Item cost amount", "Cost",
                "How many of the item one cast spends.",
                static definition => definition.CostItemCount,
                static (definition, value) => definition with { CostItemCount = Math.Max(0, value) },
                minimum: 0)
            .Integer(
                "CastTicks", "Cast time (ticks)", "Timing",
                "Preparation before the spell goes off (30 ticks = 1 second). Zero casts at once.",
                static definition => definition.CastTicks,
                static (definition, value) => definition with { CastTicks = Math.Max(0, value) },
                minimum: 0)
            .Integer(
                "CooldownTicks", "Cooldown (ticks)", "Timing",
                "Wait before the spell can be cast again (30 ticks = 1 second).",
                static definition => definition.CooldownTicks,
                static (definition, value) => definition with { CooldownTicks = Math.Max(0, value) },
                minimum: 0)
            .Text(
                "CooldownGroup", "Cooldown group", "Timing",
                "Casting one spell of a group starts the cooldown of all of them.",
                static definition => definition.CooldownGroup,
                static (definition, value) => definition with { CooldownGroup = value?.Trim() ?? string.Empty })
            .Boolean(
                "MoveWhileCasting", "Can move while casting", "Timing",
                "When off, a step cancels the cast.",
                static definition => definition.MoveWhileCasting,
                static (definition, value) => definition with { MoveWhileCasting = value })
            .Boolean(
                "InterruptedByDamage", "Damage interrupts", "Timing",
                "When on, being hurt cancels the cast.",
                static definition => definition.InterruptedByDamage,
                static (definition, value) => definition with { InterruptedByDamage = value })
            .Integer(
                "LearnAtLevel", "Learned at level", "Learning",
                "Players learn it unasked at this level. Zero means it must be taught by an item or a dialogue.",
                static definition => definition.LearnAtLevel,
                static (definition, value) => definition with { LearnAtLevel = Math.Max(0, value) },
                minimum: 0)
            .Custom(classes with
            {
                DisplayName = "Classes",
                Category = "Learning",
                Description = "The classes that may learn the spell. Empty means every class.",
            })
            .Custom(RuleLists.EffectField<SpellDefinition>(
                "Effects", "On each target", "Effects",
                "What happens to every target.",
                static definition => definition.Effects,
                static (definition, value) => definition with { Effects = value }))
            .Custom(RuleLists.EffectField<SpellDefinition>(
                "CasterEffects", "On the caster", "Effects",
                "What happens to the caster, such as a dash.",
                static definition => definition.CasterEffects,
                static (definition, value) => definition with { CasterEffects = value }))
            .Custom(RuleLists.ConditionField<SpellDefinition>(
                "Conditions", "Casting requires", "Effects",
                "What the caster needs before casting.",
                static definition => definition.Conditions,
                static (definition, value) => definition with { Conditions = value }))
            .Integer(
                "ProjectileSpeed", "Projectile speed", "Projectile",
                "World units travelled each tick (1024 is one tile). Zero hits at once.",
                static definition => definition.ProjectileSpeed,
                static (definition, value) => definition with { ProjectileSpeed = Math.Max(0, value) },
                minimum: 0)
            .Integer(
                "ProjectilePierce", "Pierces", "Projectile",
                "How many further characters the projectile passes through.",
                static definition => definition.ProjectilePierce,
                static (definition, value) => definition with { ProjectilePierce = Math.Max(0, value) },
                minimum: 0)
            .Boolean(
                "ProjectileHoming", "Follows the target", "Projectile",
                "When on, the projectile turns towards its target.",
                static definition => definition.ProjectileHoming,
                static (definition, value) => definition with { ProjectileHoming = value })
            .OptionalAsset(
                "ProjectileSprite", "Projectile picture", "Projectile",
                "The picture drawn in flight.",
                static definition => definition.ProjectileSprite.IsEmpty ? null : definition.ProjectileSprite,
                static (definition, value) => definition with { ProjectileSprite = value ?? AssetId.Empty })
            .OptionalAsset(
                "CastSound", "Cast sound", "Presentation",
                "The sound of a cast.",
                static definition => definition.CastSound.IsEmpty ? null : definition.CastSound,
                static (definition, value) => definition with { CastSound = value ?? AssetId.Empty })
            .OptionalContent<VisualEffectDefinition>(
                "CastingVisual", "Effect while casting", "Presentation",
                "Plays on the caster for as long as the cast takes.",
                static definition => definition.CastingVisual,
                static (definition, value) => definition with { CastingVisual = value })
            .OptionalContent<VisualEffectDefinition>(
                "CastVisual", "Effect on cast", "Presentation",
                "Plays on the caster when the spell goes off.",
                static definition => definition.CastVisual,
                static (definition, value) => definition with { CastVisual = value })
            .OptionalContent<VisualEffectDefinition>(
                "ProjectileVisual", "Effect of the projectile", "Presentation",
                "Trails the projectile.",
                static definition => definition.ProjectileVisual,
                static (definition, value) => definition with { ProjectileVisual = value })
            .OptionalContent<VisualEffectDefinition>(
                "ImpactVisual", "Effect on impact", "Presentation",
                "Plays on whom the spell hits, or where the projectile ends.",
                static definition => definition.ImpactVisual,
                static (definition, value) => definition with { ImpactVisual = value });
        return builder.Build();
    }

    internal static DefinitionFormSchema Status()
    {
        var builder = new DefinitionFormSchemaBuilder<StatusDefinition>();
        builder
            .Localized(
                "Name", "Name", "General",
                "Display name shown in the HUD tooltip and combat log.",
                static definition => definition.Name,
                static (definition, value) => definition with { Name = value ?? default },
                "status", "name", required: true)
            .Localized(
                "Description", "Description", "General",
                "Tooltip text explaining what this status does.",
                static definition => definition.Description,
                static (definition, value) => definition with { Description = value },
                "status", "description")
            .Text(
                "Key", "Key", "General",
                "Stable lowercase key used by apply_status, remove_status, has_status, and saves (e.g. poison, haste, stun).",
                static definition => definition.Key,
                static (definition, value) => definition with { Key = value },
                required: true)
            .Asset(
                "Icon", "Icon", "General",
                "Optional icon shown on the player HUD, target frame, and party list.",
                static definition => definition.Icon,
                static (definition, value) => definition with { Icon = value })
            .Enum(
                "Polarity", "Polarity", "Classification",
                "Positive (buff; right-click cancellable), Negative (debuff; Fair Play gated), or Neutral.",
                static definition => definition.Polarity,
                static (definition, value) => definition with { Polarity = value })
            .Enum(
                "Category", "Category", "Classification",
                "Used for curing by kind (e.g. antidote removes Poison) and diminishing returns.",
                static definition => definition.Category,
                static (definition, value) => definition with { Category = value })
            .Enum(
                "Preset", "Preset", "Classification",
                "Ready-made archetype label (Stun, Poison, Haste, Slow, etc.).",
                static definition => definition.Preset,
                static (definition, value) => definition with { Preset = value })
            .Integer(
                "DurationTicks", "Duration (ticks)", "Timing & Stacking",
                "Default duration in ticks (20 ticks = 1 second). Zero means permanent until removed.",
                static definition => definition.DurationTicks,
                static (definition, value) => definition with { DurationTicks = Math.Max(0, value) },
                minimum: 0)
            .Boolean(
                "CountsOffline", "Counts down offline", "Timing & Stacking",
                "When enabled, remaining duration keeps ticking while the player is logged out.",
                static definition => definition.CountsOffline,
                static (definition, value) => definition with { CountsOffline = value })
            .Enum(
                "Stacking", "When applied twice", "Timing & Stacking",
                "Refresh timer, Extend up to cap, Stack up to max, keep Strongest, separate PerCaster, or Refuse.",
                static definition => definition.Stacking,
                static (definition, value) => definition with { Stacking = value })
            .Integer(
                "MaxStacks", "Max stacks", "Timing & Stacking",
                "Maximum stacks when stacking is set to Stack (1..99).",
                static definition => definition.MaxStacks,
                static (definition, value) => definition with { MaxStacks = Math.Clamp(value, 1, StatusDefinition.MaxAllowedStacks) },
                minimum: 1, maximum: StatusDefinition.MaxAllowedStacks)
            .Integer(
                "MaxDurationTicks", "Max duration (ticks)", "Timing & Stacking",
                "Cap in ticks when stacking is set to Extend (0 = unlimited).",
                static definition => definition.MaxDurationTicks,
                static (definition, value) => definition with { MaxDurationTicks = Math.Max(0, value) },
                minimum: 0)
            .Integer(
                "MoveSpeedPercent", "Move speed %", "Effects",
                "Movement speed modifier in percent (e.g. -40 for Slow, +35 for Haste).",
                static definition => definition.MoveSpeedPercent,
                static (definition, value) => definition with { MoveSpeedPercent = Math.Clamp(value, -95, 300) },
                minimum: -95, maximum: 300)
            .Integer(
                "ShieldAmount", "Shield HP", "Effects",
                "Absorptive shield hit points granted per stack.",
                static definition => definition.ShieldAmount,
                static (definition, value) => definition with { ShieldAmount = Math.Max(0, value) },
                minimum: 0)
            .Integer(
                "PeriodicIntervalTicks", "Pulse interval (ticks)", "Periodic",
                "How often periodic damage or healing triggers (20 ticks = 1 second). 0 disables.",
                static definition => definition.PeriodicIntervalTicks,
                static (definition, value) => definition with { PeriodicIntervalTicks = Math.Max(0, value) },
                minimum: 0)
            .Integer(
                "PeriodicDamage", "Damage per pulse", "Periodic",
                "Hit points lost per pulse per stack.",
                static definition => definition.PeriodicDamage,
                static (definition, value) => definition with { PeriodicDamage = Math.Max(0, value) },
                minimum: 0)
            .Custom(new DefinitionFieldSpec
            {
                Name = "PeriodicDamageType",
                DisplayName = "Damage type",
                Category = "Periodic",
                Description = "Which resistance of the target answers the damage. Empty is untyped.",
                Kind = DefinitionFieldKind.Reference,
                ValueType = typeof(ContentId<DamageTypeDefinition>?),
                ReferenceKind = DefinitionReferenceKind.Definition,
                ReferenceType = typeof(DamageTypeDefinition),
                Getter = static record => ((StatusDefinition)record).PeriodicDamageType,
                Setter = static (record, value) => (StatusDefinition)record with
                {
                    PeriodicDamageType = value as ContentId<DamageTypeDefinition>?,
                },
            })
            .Integer(
                "PeriodicHeal", "Heal per pulse", "Periodic",
                "Hit points restored per pulse per stack.",
                static definition => definition.PeriodicHeal,
                static (definition, value) => definition with { PeriodicHeal = Math.Max(0, value) },
                minimum: 0)
            .Text(
                "ResistStatKey", "Resist stat", "Fairness",
                "Optional stat key (e.g. will or endurance) that grants a chance to resist.",
                static definition => definition.ResistStatKey,
                static (definition, value) => definition with { ResistStatKey = value?.Trim() ?? string.Empty })
            .Integer(
                "ResistPerPointPerMille", "Resist per point (‰)", "Fairness",
                "Per-mille resist chance per point of the resist stat (capped at 750 = 75%).",
                static definition => definition.ResistPerPointPerMille,
                static (definition, value) => definition with { ResistPerPointPerMille = Math.Clamp(value, 0, 750) },
                minimum: 0, maximum: 750)
            .Boolean(
                "DiminishingReturns", "Diminishing returns", "Fairness",
                "Shortens repeated control statuses (100% -> 50% -> 25% -> immune).",
                static definition => definition.DiminishingReturns,
                static (definition, value) => definition with { DiminishingReturns = value })
            .Custom(RuleLists.EffectField<StatusDefinition>(
                "OnStartEffects", "On start effects", "Hooks",
                "Effects triggered when this status is first applied.",
                static definition => definition.OnStartEffects,
                static (definition, value) => definition with { OnStartEffects = value }))
            .Custom(RuleLists.EffectField<StatusDefinition>(
                "OnEndEffects", "On end effects", "Hooks",
                "Effects triggered when this status expires or is removed.",
                static definition => definition.OnEndEffects,
                static (definition, value) => definition with { OnEndEffects = value }))
            .Custom(RuleLists.EffectField<StatusDefinition>(
                "OnMaxStackEffects", "On max stack effects", "Hooks",
                "Effects triggered when stacks reach Max stacks.",
                static definition => definition.OnMaxStackEffects,
                static (definition, value) => definition with { OnMaxStackEffects = value }))
            .OptionalContent<VisualEffectDefinition>(
                "Visual", "Effect while it lasts", "Presentation",
                "Keeps playing on the character for as long as the status is on it.",
                static definition => definition.Visual,
                static (definition, value) => definition with { Visual = value });
        return builder.Build();
    }
}
