using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CryBits.Content.Definitions.Cutscenes;
using CryBits.Content.Definitions.Events;
using CryBits.Core.Collections;

namespace CryBits.Content.Definitions;

/// <summary>
/// The kinds of effect, condition and event command that content files can name, and the record behind each
/// name. Immutable: registering returns a new vocabulary.
/// </summary>
public sealed partial class ContentVocabulary
{
    private readonly ImmutableDictionary<(Type Kind, string Name), Type> _byName;
    private readonly ImmutableDictionary<Type, string> _byType;
    private readonly ImmutableDictionary<string, ImmutableHashSet<string>> _windowNames;

    private ContentVocabulary(
        ImmutableDictionary<(Type Kind, string Name), Type> byName,
        ImmutableDictionary<Type, string> byType,
        ImmutableDictionary<string, ImmutableHashSet<string>> windowNames
    )
    {
        _windowNames = windowNames;
        _byName = byName;
        _byType = byType;
        Names = [.. Of<Effect>().Select(entry => entry.Name)];
    }

    /// <summary>The kinds the engine ships.</summary>
    public static ContentVocabulary BuiltIn { get; } = CreateBuiltIn();

    /// <summary>The effect names, in ordinal order.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>The number of effect kinds.</summary>
    public int Count => Names.Count;

    /// <summary>A vocabulary with no kinds.</summary>
    public static ContentVocabulary CreateEmpty() => new([], [], []);

    /// <summary>Whether an effect has the name.</summary>
    /// <param name="name">The <c>type</c> content files write.</param>
    public bool Contains(string name) => _byName.ContainsKey((typeof(Effect), name));

    /// <summary>Finds the record of an effect name.</summary>
    /// <param name="name">The <c>type</c> content files write.</param>
    /// <param name="effectType">The record type.</param>
    public bool TryGetType(string name, [MaybeNullWhen(false)] out Type effectType) =>
        _byName.TryGetValue((typeof(Effect), name), out effectType);

    /// <summary>Finds the name of an effect, condition or event command record.</summary>
    /// <param name="type">The record type.</param>
    /// <param name="name">The name content files write.</param>
    public bool TryGetName(Type type, [MaybeNullWhen(false)] out string name) => _byType.TryGetValue(type, out name);

    /// <summary>The names and records of one kind, in ordinal name order.</summary>
    /// <typeparam name="TKind"><see cref="Effect"/>, <see cref="Condition"/>, <see cref="EventCommand"/> or <see cref="CutsceneStep"/>.</typeparam>
    public IEnumerable<(string Name, Type Type)> Of<TKind>() =>
        _byName
            .Where(entry => entry.Key.Kind == typeof(TKind))
            .Select(entry => (entry.Key.Name, entry.Value))
            .OrderBy(entry => entry.Name, StringComparer.Ordinal);

    /// <summary>Adds a name a game's screen files may use, which its client part binds.</summary>
    /// <param name="kind">The binding kind, or the Gum variable it fills.</param>
    /// <param name="name">The name.</param>
    public ContentVocabulary WithWindowName(string kind, string name)
    {
        kind = WindowKind(kind);
        var group = _windowNames.GetValueOrDefault(kind) ?? [];
        return new(_byName, _byType, _windowNames.SetItem(kind, group.Add(name)));
    }

    /// <summary>Whether a game added a name for its screen files.</summary>
    /// <param name="variable">The screen variable.</param>
    /// <param name="name">The name.</param>
    public bool KnowsWindowName(string variable, string name) =>
        variable switch
        {
            "ValueName" => KnowsWindowKind("values", name)
                || KnowsWindowKind("percents", name)
                || IsDynamicVital(name, "value")
                || IsDynamicVital(name, "percent"),
            "VisibleName" => KnowsWindowKind("visible", name) || IsDynamicVital(name, "visible"),
            "ActionName" => KnowsWindowKind("actions", name) || IsDynamicAction(name),
            "ListName" => KnowsWindowKind("lists", name),
            _ => false,
        };

    private static bool IsDynamicVital(string name, string suffix)
    {
        const string Prefix = "vital.";
        if (
            !name.StartsWith(Prefix, StringComparison.Ordinal) || !name.EndsWith("." + suffix, StringComparison.Ordinal)
        )
        {
            return false;
        }

        var key = name[Prefix.Length..^(suffix.Length + 1)];
        return key.Length is > 0 and <= 32
            && key.All(static c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_');
    }

    private static bool IsDynamicAction(string name) =>
        name
            is "rpg.inventory_filter_next"
                or "rpg.inventory_filter_prev"
                or "rpg.shop_filter_next"
                or "rpg.shop_filter_prev";

    private bool KnowsWindowKind(string kind, string name) =>
        _windowNames.TryGetValue(kind, out var names) && names.Contains(name);

    /// <summary>The names a game added for one kind of binding, in ordinal order.</summary>
    /// <param name="kind">The binding kind: <c>values</c>, <c>percents</c>, <c>visible</c>, <c>actions</c> or <c>lists</c>.</param>
    public ImmutableArray<string> WindowNames(string kind) =>
        _windowNames.TryGetValue(kind, out var names) ? [.. names.Order(StringComparer.Ordinal)] : [];

    /// <summary>The exported interface-bindings document the tools and content check read.</summary>
    public string WindowBindingsJson()
    {
        var values = WindowNames("values")
            .Concat(WindowNames("percents"))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            WriteNames(writer, "values", values);
            WriteNames(writer, "percents", WindowNames("percents"));
            WriteNames(writer, "visible", WindowNames("visible"));
            WriteNames(writer, "actions", WindowNames("actions"));
            WriteNames(writer, "lists", WindowNames("lists"));
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static void WriteNames(Utf8JsonWriter writer, string name, IEnumerable<string> items)
    {
        writer.WriteStartArray(name);
        foreach (var item in items)
        {
            writer.WriteStringValue(item);
        }

        writer.WriteEndArray();
    }

    private static string WindowKind(string variable) =>
        variable switch
        {
            "ValueName" => "values",
            "VisibleName" => "visible",
            "ActionName" => "actions",
            "ListName" => "lists",
            _ => variable,
        };

    /// <summary>One line for every kind a game added, the same in equal builds.</summary>
    public IEnumerable<string> Added() =>
        _byName
            .Where(entry => !BuiltIn._byName.ContainsKey(entry.Key))
            .Select(entry => (Kind: Word(entry.Key.Kind).Replace(' ', '-'), entry.Key.Name))
            .OrderBy(entry => entry.Kind, StringComparer.Ordinal)
            .ThenBy(entry => entry.Name, StringComparer.Ordinal)
            .Select((entry, number) => $"{entry.Kind} {number} {entry.Name}");

    /// <summary>Adds a name for an effect, condition or event command record.</summary>
    /// <typeparam name="T">The concrete record type.</typeparam>
    /// <param name="name">The name content files write, such as <c>mygame.knockback</c>.</param>
    public ContentVocabulary Register<T>(string name) => Register(name, typeof(T));

    /// <summary>Adds a name for an effect, condition or event command record.</summary>
    /// <param name="name">The name content files write.</param>
    /// <param name="type">The concrete record type.</param>
    /// <exception cref="ArgumentException">The name or the type is wrong or already registered.</exception>
    public ContentVocabulary Register(string name, Type type)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(type);

        var kind =
            type.IsAssignableTo(typeof(Effect)) ? typeof(Effect)
            : type.IsAssignableTo(typeof(Condition)) ? typeof(Condition)
            : type.IsAssignableTo(typeof(EventCommand)) ? typeof(EventCommand)
            : type.IsAssignableTo(typeof(CutsceneStep)) ? typeof(CutsceneStep)
            : null;
        if (kind is null || type.IsAbstract || !type.IsClass)
        {
            throw new ArgumentException(
                $"The type {type.Name} must be a concrete record derived from Effect, Condition, EventCommand or CutsceneStep.",
                nameof(type)
            );
        }

        var word = Word(kind);
        if (
            !(kind == typeof(EventCommand) || kind == typeof(CutsceneStep) ? CamelPattern() : NamePattern()).IsMatch(
                name
            )
        )
        {
            throw new ArgumentException(
                $"The {word} type name '{name}' must be identifiers separated by dots, such as 'damage' or 'mygame.knockback'.",
                nameof(name)
            );
        }

        if (kind == typeof(Effect) && Encoding.UTF8.GetByteCount(name) > FixedString64.Capacity)
        {
            throw new ArgumentException(
                $"The effect type name '{name}' is {Encoding.UTF8.GetByteCount(name)} UTF-8 bytes, above the {FixedString64.Capacity}-byte EffectAppliedEvent limit.",
                nameof(name)
            );
        }

        if (_byName.ContainsKey((kind, name)))
        {
            throw new ArgumentException($"The {word} type name '{name}' is already registered.", nameof(name));
        }

        if (_byType.TryGetValue(type, out var registered))
        {
            throw new ArgumentException(
                $"The {word} type {type.Name} is already registered as '{registered}'.",
                nameof(type)
            );
        }

        return new ContentVocabulary(_byName.Add((kind, name), type), _byType.Add(type, name), _windowNames);
    }

    private static string Word(Type kind) =>
        kind == typeof(Effect) ? "effect"
        : kind == typeof(Condition) ? "condition"
        : kind == typeof(EventCommand) ? "event command"
        : "cutscene step";

    private static ContentVocabulary CreateBuiltIn()
    {
        var vocabulary = CreateEmpty()
            .Register<DamageEffect>(EffectTypes.Damage)
            .Register<HealEffect>(EffectTypes.Heal)
            .Register<ChangeVitalEffect>(EffectTypes.ChangeVital)
            .Register<GiveItemEffect>(EffectTypes.GiveItem)
            .Register<TakeItemEffect>(EffectTypes.TakeItem)
            .Register<GiveExperienceEffect>(EffectTypes.GiveExperience)
            .Register<WarpEffect>(EffectTypes.Warp)
            .Register<SetRespawnEffect>(EffectTypes.SetRespawn)
            .Register<ApplyStatusEffect>(EffectTypes.ApplyStatus)
            .Register<RemoveStatusEffect>(EffectTypes.RemoveStatus)
            .Register<LearnSpellEffect>(EffectTypes.LearnSpell)
            .Register<LearnRecipeEffect>(EffectTypes.LearnRecipe)
            .Register<DashEffect>(EffectTypes.Dash)
            .Register<SetVariableEffect>(EffectTypes.SetVariable)
            .Register<FullRestoreEffect>(EffectTypes.FullRestore)
            .Register<DrainEffect>(EffectTypes.Drain)
            .Register<ReviveEffect>(EffectTypes.Revive)
            .Register<GiveStatPointsEffect>(EffectTypes.GiveStatPoints)
            .Register<ChangeClassEffect>(EffectTypes.ChangeClass)
            .Register<ResetStatsEffect>(EffectTypes.ResetStats)
            .Register<PlayVisualEffect>(EffectTypes.PlayVisual)
            .Register<SummonEffect>(EffectTypes.Summon)
            .Register<LevelCondition>(ConditionTypes.Level)
            .Register<ClassCondition>(ConditionTypes.Class)
            .Register<StatCondition>(ConditionTypes.Stat)
            .Register<VitalPercentCondition>(ConditionTypes.VitalPercent)
            .Register<HasItemCondition>(ConditionTypes.HasItem)
            .Register<ItemEquippedCondition>(ConditionTypes.ItemEquipped)
            .Register<FreeBagSlotsCondition>(ConditionTypes.FreeBagSlots)
            .Register<QuestStateCondition>(ConditionTypes.QuestState)
            .Register<VariableCondition>(ConditionTypes.Variable)
            .Register<MapCondition>(ConditionTypes.Map)
            .Register<PartySizeCondition>(ConditionTypes.PartySize)
            .Register<ChanceCondition>(ConditionTypes.Chance)
            .Register<FormulaCondition>(ConditionTypes.Formula)
            .Register<HasStatusCondition>(ConditionTypes.HasStatus)
            .Register<AllCondition>(ConditionTypes.All)
            .Register<AnyCondition>(ConditionTypes.Any)
            .Register<NoneCondition>(ConditionTypes.None)
            .Register<EffectsCommand>("effects")
            .Register<SayCommand>("say")
            .Register<ChoicesCommand>("choices")
            .Register<IfCommand>("if")
            .Register<WaitCommand>("wait")
            .Register<EndCommand>("end")
            .Register<RepeatCommand>("repeat")
            .Register<CallCommand>("call")
            .Register<BreakCommand>("break")
            .Register<NoticeCommand>("notice")
            .Register<SoundCommand>("sound")
            .Register<MusicCommand>("music")
            .Register<ShopCommand>("shop")
            .Register<BankCommand>("bank")
            .Register<CraftingCommand>("crafting")
            .Register<WalkCommand>("walk")
            .Register<FaceCommand>("face")
            .Register<SpawnNpcCommand>("spawn")
            .Register<RemoveNpcCommand>("despawn")
            .Register<HideNpcCommand>("hide")
            .Register<LookCommand>("look")
            .Register<TitleCommand>("title")
            .Register<NameColorCommand>("nameColor")
            .Register<QuestCommand>("quest")
            .Register<VisualCommand>("visual")
            .Register<CutsceneCommand>("cutscene")
            .Register<CameraStep>("camera")
            .Register<FadeStep>("fade")
            .Register<BarsStep>("bars")
            .Register<TitleStep>("title")
            .Register<ZoomStep>("zoom")
            .Register<ShakeStep>("shake")
            .Register<AppearStep>("appear")
            .Register<LeaveStep>("leave")
            .Register<ActorWalkStep>("walk")
            .Register<TurnStep>("turn")
            .Register<AnimateStep>("animate")
            .Register<EmoteStep>("emote")
            .Register<PictureStep>("picture")
            .Register<MusicStep>("music")
            .Register<SoundStep>("sound")
            .Register<DialogueStep>("dialogue");
        foreach (var name in BuiltInWindowNames.Values)
        {
            vocabulary = vocabulary.WithWindowName("values", name);
        }

        foreach (var name in BuiltInWindowNames.Percents)
        {
            vocabulary = vocabulary.WithWindowName("percents", name);
        }

        foreach (var name in BuiltInWindowNames.VisibleFlags)
        {
            vocabulary = vocabulary.WithWindowName("visible", name);
        }

        foreach (var name in BuiltInWindowNames.Actions)
        {
            vocabulary = vocabulary.WithWindowName("actions", name);
        }

        foreach (var name in BuiltInWindowNames.Lists)
        {
            vocabulary = vocabulary.WithWindowName("lists", name);
        }

        return vocabulary;
    }

    [GeneratedRegex(@"^[a-z0-9_]+(\.[a-z0-9_]+)*$")]
    private static partial Regex NamePattern();

    [GeneratedRegex(@"^[a-z][a-zA-Z0-9_]*(\.[a-z][a-zA-Z0-9_]*)*$")]
    private static partial Regex CamelPattern();
}
