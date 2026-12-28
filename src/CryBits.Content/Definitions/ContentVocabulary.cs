using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.RegularExpressions;
using CryBits.Core.Collections;

namespace CryBits.Content.Definitions;

/// <summary>
/// The kinds of effect, condition and event command that content files can name, and the record behind each
/// name. Immutable: registering returns a new vocabulary.
/// </summary>
public sealed partial class ContentVocabulary
{
    private static readonly ContentVocabulary BuiltInVocabulary = CreateBuiltIn();

    private readonly ImmutableDictionary<(Type Kind, string Name), Type> _byName;
    private readonly ImmutableDictionary<Type, string> _byType;
    private readonly ImmutableHashSet<(string Variable, string Name)> _windowNames;

    private ContentVocabulary(
        ImmutableDictionary<(Type Kind, string Name), Type> byName,
        ImmutableDictionary<Type, string> byType,
        ImmutableHashSet<(string Variable, string Name)> windowNames)
    {
        _windowNames = windowNames;
        _byName = byName;
        _byType = byType;
        Names = [.. Of<Effect>().Select(entry => entry.Name)];
    }

    /// <summary>The kinds the engine ships.</summary>
    public static ContentVocabulary BuiltIn => BuiltInVocabulary;

    /// <summary>The effect names, in ordinal order.</summary>
    public IReadOnlyList<string> Names { get; }

    /// <summary>The number of effect kinds.</summary>
    public int Count => Names.Count;

    /// <summary>A vocabulary with no kinds.</summary>
    public static ContentVocabulary CreateEmpty() =>
        new(ImmutableDictionary<(Type, string), Type>.Empty, ImmutableDictionary<Type, string>.Empty, []);

    /// <summary>Whether an effect has the name.</summary>
    /// <param name="name">The <c>type</c> content files write.</param>
    public bool Contains(string name) => _byName.ContainsKey((typeof(Effect), name));

    /// <summary>Finds the record of an effect name.</summary>
    /// <param name="name">The <c>type</c> content files write.</param>
    /// <param name="effectType">The record type.</param>
    public bool TryGetType(string name, [MaybeNullWhen(false)] out Type effectType) =>
        _byName.TryGetValue((typeof(Effect), name), out effectType!);

    /// <summary>Finds the name of an effect, condition or event command record.</summary>
    /// <param name="type">The record type.</param>
    /// <param name="name">The name content files write.</param>
    public bool TryGetName(Type type, [MaybeNullWhen(false)] out string name) =>
        _byType.TryGetValue(type, out name!);

    /// <summary>The names and records of one kind, in ordinal name order.</summary>
    /// <typeparam name="TKind"><see cref="Effect"/>, <see cref="Condition"/>, <see cref="EventCommand"/> or <see cref="CutsceneStep"/>.</typeparam>
    public IEnumerable<(string Name, Type Type)> Of<TKind>() =>
        _byName.Where(entry => entry.Key.Kind == typeof(TKind))
            .Select(entry => (entry.Key.Name, entry.Value))
            .OrderBy(entry => entry.Name, StringComparer.Ordinal);

    /// <summary>Adds a name a game's screen files may use, which its client part binds.</summary>
    /// <param name="variable">The screen variable: <c>ValueName</c> or <c>ActionName</c>.</param>
    /// <param name="name">The name.</param>
    public ContentVocabulary WithWindowName(string variable, string name) =>
        new(_byName, _byType, _windowNames.Add((variable, name)));

    /// <summary>Whether a game added a name for its screen files.</summary>
    /// <param name="variable">The screen variable.</param>
    /// <param name="name">The name.</param>
    public bool KnowsWindowName(string variable, string name) => _windowNames.Contains((variable, name));

    /// <summary>One line for every kind a game added, the same in equal builds.</summary>
    public IEnumerable<string> Added() =>
        _byName.Where(entry => !BuiltInVocabulary._byName.ContainsKey(entry.Key))
            .Select(entry => (Kind: Word(entry.Key.Kind).Replace(' ', '-'), entry.Key.Name))
            .Concat(_windowNames.Select(entry => (Kind: "window", Name: $"{entry.Variable}:{entry.Name}")))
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

        var kind = type.IsAssignableTo(typeof(Effect)) ? typeof(Effect)
            : type.IsAssignableTo(typeof(Condition)) ? typeof(Condition)
            : type.IsAssignableTo(typeof(EventCommand)) ? typeof(EventCommand)
            : type.IsAssignableTo(typeof(CutsceneStep)) ? typeof(CutsceneStep)
            : null;
        if (kind is null || type.IsAbstract || !type.IsClass)
        {
            throw new ArgumentException(
                $"The type {type.Name} must be a concrete record derived from Effect, Condition, EventCommand or CutsceneStep.",
                nameof(type));
        }

        var word = Word(kind);
        if (!(kind == typeof(EventCommand) || kind == typeof(CutsceneStep) ? CamelPattern() : NamePattern()).IsMatch(name))
        {
            throw new ArgumentException(
                $"The {word} type name '{name}' must be identifiers separated by dots, such as 'damage' or 'mygame.knockback'.",
                nameof(name));
        }

        if (kind == typeof(Effect) && Encoding.UTF8.GetByteCount(name) > FixedString64.Capacity)
        {
            throw new ArgumentException(
                $"The effect type name '{name}' is {Encoding.UTF8.GetByteCount(name)} UTF-8 bytes, above the {FixedString64.Capacity}-byte EffectAppliedEvent limit.",
                nameof(name));
        }

        if (_byName.ContainsKey((kind, name)))
        {
            throw new ArgumentException($"The {word} type name '{name}' is already registered.", nameof(name));
        }

        if (_byType.TryGetValue(type, out var registered))
        {
            throw new ArgumentException(
                $"The {word} type {type.Name} is already registered as '{registered}'.",
                nameof(type));
        }

        return new ContentVocabulary(_byName.Add((kind, name), type), _byType.Add(type, name), _windowNames);
    }

    private static string Word(Type kind) =>
        kind == typeof(Effect) ? "effect" : kind == typeof(Condition) ? "condition"
            : kind == typeof(EventCommand) ? "event command" : "cutscene step";

    private static ContentVocabulary CreateBuiltIn() =>
        CreateEmpty()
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

    [GeneratedRegex(@"^[a-z0-9_]+(\.[a-z0-9_]+)*$")]
    private static partial Regex NamePattern();

    [GeneratedRegex(@"^[a-z][a-zA-Z0-9_]*(\.[a-z][a-zA-Z0-9_]*)*$")]
    private static partial Regex CamelPattern();
}
