using CryBits.Content.Definitions;

namespace CryBits.Simulation.Effects;

/// <summary>
/// A non-generic adapter over one typed effect handler.
/// </summary>
internal abstract class EffectHandler
{
    internal abstract Type EffectType { get; }

    internal abstract bool Apply(EffectContext context, Effect effect);
}

/// <summary>
/// The immutable mapping from effect record types to their handlers.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="BuiltIn"/> holds handlers for the nine engine effects. A module obtains a registry
/// that also knows its effect by calling <see cref="Register{TEffect}(IEffectHandler{TEffect})"/> on
/// the registry it is given; the original instance is unchanged and nothing is stored statically.
/// </para>
/// <para>
/// The registry is keyed by the effect record type, because the content bundle already carries the
/// typed effect record; the JSON discriminator is owned by <see cref="EffectRegistry"/>.
/// </para>
/// </remarks>
public sealed class EffectHandlerRegistry
{
    private static readonly EffectHandlerRegistry BuiltInRegistry = CreateBuiltIn();

    private readonly Dictionary<Type, EffectHandler> _handlers;

    private EffectHandlerRegistry(Dictionary<Type, EffectHandler> handlers) => _handlers = handlers;

    /// <summary>The registry with every built-in effect handler.</summary>
    public static EffectHandlerRegistry BuiltIn => BuiltInRegistry;

    /// <summary>The number of registered handlers.</summary>
    public int Count => _handlers.Count;

    /// <summary>Gets whether an effect record type has a handler.</summary>
    /// <typeparam name="TEffect">The effect record type.</typeparam>
    /// <returns><see langword="true"/> when the type is registered.</returns>
    public bool Contains<TEffect>()
        where TEffect : Effect => _handlers.ContainsKey(typeof(TEffect));

    /// <summary>Gets whether an effect record type has a handler.</summary>
    /// <param name="effectType">The effect record type.</param>
    /// <returns><see langword="true"/> when the type is registered.</returns>
    public bool Contains(Type effectType) => _handlers.ContainsKey(effectType);

    /// <summary>Returns a new registry that also handles one effect record type.</summary>
    /// <typeparam name="TEffect">The effect record type.</typeparam>
    /// <param name="handler">The handler that applies the effect.</param>
    /// <returns>A registry including the new handler; this registry is unchanged.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="handler"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">The effect type already has a handler.</exception>
    public EffectHandlerRegistry Register<TEffect>(IEffectHandler<TEffect> handler)
        where TEffect : Effect
    {
        ArgumentNullException.ThrowIfNull(handler);

        if (_handlers.ContainsKey(typeof(TEffect)))
        {
            throw new ArgumentException(
                $"The effect type {typeof(TEffect).Name} already has a handler.",
                nameof(handler));
        }

        var handlers = new Dictionary<Type, EffectHandler>(_handlers)
        {
            [typeof(TEffect)] = new TypedHandler<TEffect>(handler),
        };
        return new EffectHandlerRegistry(handlers);
    }

    internal bool TryGet(Type effectType, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out EffectHandler handler) =>
        _handlers.TryGetValue(effectType, out handler);

    private static EffectHandlerRegistry CreateBuiltIn() =>
        new(new Dictionary<Type, EffectHandler>
        {
            [typeof(DamageEffect)] = new TypedHandler<DamageEffect>(new DamageEffectHandler()),
            [typeof(HealEffect)] = new TypedHandler<HealEffect>(new HealEffectHandler()),
            [typeof(ChangeVitalEffect)] = new TypedHandler<ChangeVitalEffect>(new ChangeVitalEffectHandler()),
            [typeof(GiveItemEffect)] = new TypedHandler<GiveItemEffect>(new GiveItemEffectHandler()),
            [typeof(TakeItemEffect)] = new TypedHandler<TakeItemEffect>(new TakeItemEffectHandler()),
            [typeof(GiveExperienceEffect)] = new TypedHandler<GiveExperienceEffect>(new GiveExperienceEffectHandler()),
            [typeof(WarpEffect)] = new TypedHandler<WarpEffect>(new WarpEffectHandler()),
            [typeof(ApplyStatusEffect)] = new TypedHandler<ApplyStatusEffect>(new ApplyStatusEffectHandler()),
            [typeof(RemoveStatusEffect)] = new TypedHandler<RemoveStatusEffect>(new RemoveStatusEffectHandler()),
        });

    private sealed class TypedHandler<TEffect>(IEffectHandler<TEffect> inner) : EffectHandler
        where TEffect : Effect
    {
        internal override Type EffectType => typeof(TEffect);

        internal override bool Apply(EffectContext context, Effect effect) =>
            inner.Apply(context, (TEffect)effect);
    }
}
