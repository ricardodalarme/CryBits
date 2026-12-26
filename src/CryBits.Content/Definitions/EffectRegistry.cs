using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.RegularExpressions;
using CryBits.Core.Collections;

namespace CryBits.Content.Definitions;

/// <summary>
/// An open, immutable lookup between JSON effect discriminator names and effect record types.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="BuiltIn"/> holds the engine's nine effect kinds. A module derives its own record from
/// <see cref="Effect"/>, registers its discriminator and codec with <c>Register</c>, and obtains a
/// registry that also knows its kind at every content boundary; the original registry is unchanged,
/// and nothing is stored statically.
/// </para>
/// <para>
/// Names are lowercase identifiers with optional dot-separated module segments, such as
/// <c>damage</c> or <c>mygame.knockback</c>, so a JSON <c>type</c> never depends on a CLR type name or
/// on the host culture.
/// </para>
/// </remarks>
public sealed partial class EffectRegistry
{
    private static readonly EffectRegistry BuiltInRegistry = CreateBuiltIn();

    private readonly Dictionary<string, Type> _byName;
    private readonly Dictionary<Type, string> _byType;
    private readonly ImmutableArray<string> _names;

    private EffectRegistry(
        Dictionary<string, Type> byName,
        Dictionary<Type, string> byType)
    {
        _byName = byName;
        _byType = byType;
        var names = new string[byName.Count];
        byName.Keys.CopyTo(names, 0);
        Array.Sort(names, StringComparer.Ordinal);
        _names = [.. names];
    }

    /// <summary>The registry holding every built-in effect kind.</summary>
    public static EffectRegistry BuiltIn => BuiltInRegistry;

    /// <summary>The number of registered effect kinds.</summary>
    public int Count => _byName.Count;

    /// <summary>Every registered discriminator name in ascending ordinal order.</summary>
    public IReadOnlyList<string> Names => _names;

    /// <summary>Creates an empty registry.</summary>
    /// <returns>A registry with no effect kinds.</returns>
    public static EffectRegistry CreateEmpty() =>
        new(new Dictionary<string, Type>(StringComparer.Ordinal), []);

    /// <summary>Gets whether a JSON discriminator name is registered.</summary>
    /// <param name="name">The discriminator name.</param>
    /// <returns><see langword="true"/> when the name maps to an effect type.</returns>
    public bool Contains(string name) => _byName.ContainsKey(name);

    /// <summary>Resolves a JSON discriminator name to its effect record type.</summary>
    /// <param name="name">The discriminator name.</param>
    /// <param name="effectType">The matching effect record type when found.</param>
    /// <returns><see langword="true"/> when the name is registered.</returns>
    public bool TryGetType(string name, [MaybeNullWhen(false)] out Type effectType) =>
        _byName.TryGetValue(name, out effectType!);

    /// <summary>Resolves an effect record type to its JSON discriminator name.</summary>
    /// <param name="effectType">The effect record type.</param>
    /// <param name="name">The matching discriminator name when found.</param>
    /// <returns><see langword="true"/> when the type is registered.</returns>
    public bool TryGetName(Type effectType, [MaybeNullWhen(false)] out string name) =>
        _byType.TryGetValue(effectType, out name!);

    /// <summary>Returns a new registry that also maps a name to an effect record type.</summary>
    /// <typeparam name="TEffect">The effect record type.</typeparam>
    /// <param name="name">The JSON discriminator name.</param>
    /// <returns>A registry including the new kind; this registry is unchanged.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The name is not a lowercase discriminator, the type is not a concrete effect, or either is
    /// already registered.
    /// </exception>
    public EffectRegistry Register<TEffect>(string name)
        where TEffect : Effect =>
        RegisterCore(name, typeof(TEffect));

    /// <summary>Returns a new registry that also maps a name to an effect record type.</summary>
    /// <param name="name">The JSON discriminator name.</param>
    /// <param name="effectType">The effect record type.</param>
    /// <returns>A registry including the new kind; this registry is unchanged.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="name"/> or <paramref name="effectType"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// The name is not a lowercase discriminator, the type is not a concrete effect, or either is
    /// already registered.
    /// </exception>
    public EffectRegistry Register(string name, Type effectType) =>
        RegisterCore(name, effectType);

    private EffectRegistry RegisterCore(string name, Type effectType)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(effectType);

        if (!NamePattern().IsMatch(name))
        {
            throw new ArgumentException(
                $"The effect type name '{name}' must be lowercase identifiers separated by dots, such as 'damage' or 'mygame.knockback'.",
                nameof(name));
        }

        if (Encoding.UTF8.GetByteCount(name) > FixedString64.Capacity)
        {
            throw new ArgumentException(
                $"The effect type name '{name}' is {Encoding.UTF8.GetByteCount(name)} UTF-8 bytes, above the {FixedString64.Capacity}-byte EffectAppliedEvent limit.",
                nameof(name));
        }

        if (!typeof(Effect).IsAssignableFrom(effectType) || effectType.IsAbstract || !effectType.IsClass)
        {
            throw new ArgumentException(
                $"The type {effectType.Name} must be a concrete record derived from Effect.",
                nameof(effectType));
        }

        if (_byName.ContainsKey(name))
        {
            throw new ArgumentException($"The effect type name '{name}' is already registered.", nameof(name));
        }

        if (_byType.ContainsKey(effectType))
        {
            throw new ArgumentException(
                $"The effect type {effectType.Name} is already registered as '{_byType[effectType]}'.",
                nameof(effectType));
        }

        var byName = new Dictionary<string, Type>(_byName, StringComparer.Ordinal) { [name] = effectType };
        var byType = new Dictionary<Type, string>(_byType) { [effectType] = name };
        return new EffectRegistry(byName, byType);
    }

    private static EffectRegistry CreateBuiltIn() =>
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
            .Register<DashEffect>(EffectTypes.Dash)
            .Register<SetVariableEffect>(EffectTypes.SetVariable)
            .Register<FullRestoreEffect>(EffectTypes.FullRestore)
            .Register<DrainEffect>(EffectTypes.Drain)
            .Register<ReviveEffect>(EffectTypes.Revive)
            .Register<GiveStatPointsEffect>(EffectTypes.GiveStatPoints)
            .Register<ChangeClassEffect>(EffectTypes.ChangeClass)
            .Register<ResetStatsEffect>(EffectTypes.ResetStats)
            .Register<PlayVisualEffect>(EffectTypes.PlayVisual);

    [GeneratedRegex(@"^[a-z0-9_]+(\.[a-z0-9_]+)*$")]
    private static partial Regex NamePattern();
}
