using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Combat;
using CryBits.Content.Definitions.Crafting;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Dialogues;
using CryBits.Content.Definitions.Events;
using CryBits.Content.Definitions.Items;
using CryBits.Content.Definitions.Npcs;
using CryBits.Content.Definitions.Quests;
using CryBits.Content.Definitions.Shops;
using CryBits.Content.Definitions.Spells;
using CryBits.Content.Definitions.Stats;
using CryBits.Content.Definitions.Statuses;
using CryBits.Content.Definitions.Tilesets;

namespace CryBits.Content.Catalogs;

/// <summary>
/// One content type, made from its record and <see cref="DefinitionAttribute"/>. Files, bundles, the editor
/// and the tools all work from it, so a new type needs no list of its own anywhere else.
/// </summary>
public abstract class ContentType
{
    private static readonly ConcurrentDictionary<Type, ContentType> Cache = new();

    private ContentType(Type recordType, DefinitionAttribute? attribute, bool builtIn)
    {
        RecordType = recordType;
        IsBuiltIn = builtIn;
        Name = string.IsNullOrWhiteSpace(attribute?.Name) ? recordType.Name : attribute.Name;
        ListName = attribute?.List ?? Name;
        Title = attribute?.Title ?? TitleOf(recordType, attribute?.Name);
        OwnScreen = attribute?.OwnScreen ?? false;
    }

    /// <summary>The types of the engine, in the order a bundle holds them.</summary>
    public static ImmutableArray<ContentType> BuiltIn { get; } =
    [
        Engine<ClassDefinition>(),
        Engine<ItemDefinition>(),
        Engine<NpcDefinition>(),
        Engine<ShopDefinition>(),
        Engine<TilesetDefinition>(),
        Engine<DialogueDefinition>(),
        Engine<QuestDefinition>(),
        Engine<StatDefinition>(),
        Engine<VitalDefinition>(),
        Engine<EquipmentSlotDefinition>(),
        Engine<ItemCategoryDefinition>(),
        Engine<DamageTypeDefinition>(),
        Engine<RarityDefinition>(),
        Engine<WeatherDefinition>(),
        Engine<VariableDefinition>(),
        Engine<StatusDefinition>(),
        Engine<SpellDefinition>(),
        Engine<AreaDefinition>(),
        Engine<SummonDefinition>(),
        Engine<LootTableDefinition>(),
        Engine<EventDefinition>(),
        Engine<VisualEffectDefinition>(),
        Engine<BankDefinition>(),
        Engine<CutsceneDefinition>(),
        Engine<EmoteDefinition>(),
        Engine<ChatChannelDefinition>(),
        Engine<CraftingStationDefinition>(),
        Engine<ProfessionDefinition>(),
        Engine<RecipeDefinition>(),
        Engine<GatheringDefinition>(),
        Engine<StaffRoleDefinition>(),
    ];

    /// <summary>The record one definition of the type is.</summary>
    public Type RecordType { get; }

    /// <summary>The name, such as <c>item</c> or <c>mygame.ore</c>.</summary>
    public string Name { get; }

    /// <summary>The name of its list in definition files, such as <c>items</c>.</summary>
    public string ListName { get; }

    /// <summary>The words the editor shows.</summary>
    public string Title { get; }

    /// <summary>Whether the engine defines the type; otherwise a module does.</summary>
    public bool IsBuiltIn { get; }

    /// <summary>Whether the type has its own editor screen instead of a tab among the definitions.</summary>
    public bool OwnScreen { get; }

    /// <summary>Where the type sorts: the engine's types in bundle order, then the module types.</summary>
    public int Order => IsBuiltIn ? BuiltIn.IndexOf(this) : BuiltIn.Length;

    /// <summary>The content type of a record.</summary>
    /// <typeparam name="T">The definition type.</typeparam>
    public static ContentType Of<T>()
        where T : Definition<T> => Of(typeof(T));

    /// <summary>The content type of a record.</summary>
    /// <param name="recordType">A record that derives from <see cref="Definition{T}"/>.</param>
    public static ContentType Of(Type recordType)
    {
        ArgumentNullException.ThrowIfNull(recordType);
        foreach (var type in BuiltIn)
        {
            if (type.RecordType == recordType)
            {
                return type;
            }
        }

        return Cache.GetOrAdd(recordType, static found => Create(found, builtIn: false));
    }

    /// <summary>
    /// The type a name means: its name, list name or plural, ignoring case; <see langword="null"/> when none does.
    /// </summary>
    /// <param name="name">The text, such as <c>item</c>, <c>items</c> or <c>mygame.ore</c>.</param>
    /// <param name="modules">The types the game's modules add.</param>
    public static ContentType? Find(string? name, IEnumerable<ContentType>? modules = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        return BuiltIn.Concat(modules ?? []).FirstOrDefault(type => type.Answers(name));
    }

    /// <summary>The identity of one definition of this type.</summary>
    /// <param name="definition">A record of <see cref="RecordType"/>.</param>
    public abstract Guid IdOf(object definition);

    /// <summary>A catalog of definitions of this type.</summary>
    /// <param name="definitions">Records of <see cref="RecordType"/>.</param>
    /// <exception cref="ArgumentException">Two of them have the same identity, or one has none.</exception>
    public abstract IDefinitionCatalog CreateCatalog(IEnumerable<object> definitions);

    /// <summary>A catalog of this type with no definitions.</summary>
    public abstract IDefinitionCatalog EmptyCatalog { get; }

    /// <summary>The catalog of this type in a set, empty when the set holds none.</summary>
    /// <param name="set">The definitions.</param>
    public IDefinitionCatalog Catalog(DefinitionSet set)
    {
        ArgumentNullException.ThrowIfNull(set);
        return set.Find(RecordType) ?? EmptyCatalog;
    }

    /// <summary>The definitions of this type in a set, in identity order.</summary>
    /// <param name="set">The definitions.</param>
    public IReadOnlyList<object> Items(DefinitionSet set) => Catalog(set).Definitions;

    /// <summary>A set whose list of this type is the given definitions.</summary>
    /// <param name="set">The set to start from.</param>
    /// <param name="definitions">Records of <see cref="RecordType"/>.</param>
    public DefinitionSet With(DefinitionSet set, IEnumerable<object> definitions)
    {
        ArgumentNullException.ThrowIfNull(set);
        return set.WithCatalog(CreateCatalog(definitions));
    }

    // Both ends of the bundle's definitions section; the records are its format.
    internal abstract void Write(Utf8JsonWriter writer, DefinitionSet set, JsonSerializerOptions options);

    internal abstract DefinitionSet Read(ref Utf8JsonReader reader, DefinitionSet set, JsonSerializerOptions options);

    /// <inheritdoc />
    public override string ToString() => Title;

    // Also answers "loottable" and "equipmentslot": the name without its dashes, and the list name's singular.
    private bool Answers(string text) =>
        Same(text, Name)
        || Same(text, Name.Replace("-", string.Empty, StringComparison.Ordinal))
        || Same(text, Name + "s")
        || Same(text, ListName)
        || Same(text + "s", ListName)
        // "categories" and "itemcategory" are the plural and the singular of the two names of item categories.
        || (RecordType == typeof(ItemCategoryDefinition) && (Same(text, "categories") || Same(text, "itemcategory")));

    private static bool Same(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static Typed<T> Engine<T>()
        where T : Definition<T> => new(typeof(T).GetCustomAttribute<DefinitionAttribute>(), builtIn: true);

    private static ContentType Create(Type recordType, bool builtIn) =>
        (ContentType)
            Activator.CreateInstance(
                typeof(Typed<>).MakeGenericType(recordType),
                recordType.GetCustomAttribute<DefinitionAttribute>(inherit: false),
                builtIn
            )!;

    // "mygame.ore_node" reads as "Ore node": the prefix only keeps modules apart.
    private static string TitleOf(Type recordType, string? name)
    {
        var words = name is null
            ? (
                recordType.Name.EndsWith("Definition", StringComparison.Ordinal)
                    ? recordType.Name[..^"Definition".Length]
                    : recordType.Name
            )
            : name[(name.LastIndexOf('.', StringComparison.Ordinal) + 1)..];
        words = words.Replace('_', ' ');
        return words.Length == 0 ? words : char.ToUpperInvariant(words[0]) + words[1..];
    }

    private sealed class Typed<T>(DefinitionAttribute? attribute, bool builtIn)
        : ContentType(typeof(T), attribute, builtIn)
        where T : Definition<T>
    {
        public override IDefinitionCatalog EmptyCatalog => DefinitionCatalog<T>.Empty;

        public override Guid IdOf(object definition) => ((T)definition).Id.Value;

        public override IDefinitionCatalog CreateCatalog(IEnumerable<object> definitions) =>
            new DefinitionCatalog<T>(definitions.Cast<T>());

        internal override void Write(Utf8JsonWriter writer, DefinitionSet set, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, set.Get<T>().Items, options);

        internal override DefinitionSet Read(
            ref Utf8JsonReader reader,
            DefinitionSet set,
            JsonSerializerOptions options
        ) =>
            set.WithCatalog(
                new DefinitionCatalog<T>(
                    JsonSerializer.Deserialize<T[]>(ref reader, options)
                        ?? throw new JsonException($"'{ListName}' is null.")
                )
            );
    }
}
