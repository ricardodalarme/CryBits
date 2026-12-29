using System.Collections.Immutable;
using CryBits.Content.Definitions;
using CryBits.Contracts.Commands;

namespace CryBits.Gameplay.Server.Effects;

/// <summary>
/// A non-generic adapter over one typed effect handler.
/// </summary>
internal abstract class EffectHandler
{
    internal abstract Type EffectType { get; }

    internal abstract bool ReachesDead { get; }

    internal abstract bool Apply(EffectContext context, Effect effect);

    internal abstract CommandRejectionReason? Check(in EffectCheckContext context, Effect effect);
}

/// <summary>
/// The immutable mapping from effect record types to their handlers.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="BuiltIn"/> holds handlers for the engine effects. A module obtains a registry
/// that also knows its effect by calling its <c>Register</c> method with the handler (and optional
/// reads and writes); the original instance is unchanged and nothing is stored statically.
/// </para>
/// <para>
/// The registry is keyed by the effect record type, because the content bundle already carries the
/// typed effect record; the JSON discriminator is owned by <see cref="ContentVocabulary"/>.
/// </para>
/// </remarks>
public sealed class EffectHandlerRegistry
{
    private readonly Dictionary<Type, EffectHandler> _handlers;
    private readonly ImmutableArray<Type> _reads;
    private readonly ImmutableArray<Type> _writes;

    private EffectHandlerRegistry(
        Dictionary<Type, EffectHandler> handlers,
        ImmutableArray<Type> reads,
        ImmutableArray<Type> writes
    )
    {
        _handlers = handlers;
        _reads = reads;
        _writes = writes;
    }

    /// <summary>Creates an empty registry.</summary>
    internal EffectHandlerRegistry()
        : this([], [], []) { }

    /// <summary>The registry with every built-in effect handler.</summary>
    public static EffectHandlerRegistry BuiltIn => BuiltInEffectHandlers.Handlers;

    /// <summary>The number of registered handlers.</summary>
    public int Count => _handlers.Count;

    /// <summary>The component types the registered handlers declare they read, in stable type-name order.</summary>
    public IReadOnlyList<Type> Reads => _reads;

    /// <summary>The component types the registered handlers declare they write, in stable type-name order.</summary>
    public IReadOnlyList<Type> Writes => _writes;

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
    /// <param name="reads">The component types the handler reads, or <see langword="null"/> for none.</param>
    /// <param name="writes">The component types the handler writes, or <see langword="null"/> for none.</param>
    /// <returns>A registry including the new handler; this registry is unchanged.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="handler"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// The effect type already has a handler, or a declared component type is null.
    /// </exception>
    public EffectHandlerRegistry Register<TEffect>(
        IEffectHandler<TEffect> handler,
        IReadOnlyList<Type>? reads = null,
        IReadOnlyList<Type>? writes = null
    )
        where TEffect : Effect
    {
        ArgumentNullException.ThrowIfNull(handler);

        if (_handlers.ContainsKey(typeof(TEffect)))
        {
            throw new ArgumentException(
                $"The effect type {typeof(TEffect).Name} already has a handler.",
                nameof(handler)
            );
        }

        var handlers = new Dictionary<Type, EffectHandler>(_handlers)
        {
            [typeof(TEffect)] = new TypedHandler<TEffect>(handler),
        };
        return new EffectHandlerRegistry(
            handlers,
            Merge(_reads, reads, nameof(reads)),
            Merge(_writes, writes, nameof(writes))
        );
    }

    private static ImmutableArray<Type> Merge(
        ImmutableArray<Type> existing,
        IReadOnlyList<Type>? added,
        string parameterName
    )
    {
        if (added is null || added.Count == 0)
        {
            return existing;
        }

        var types = new List<Type>(existing);
        for (var index = 0; index < added.Count; index++)
        {
            var type = added[index]
                ?? throw new ArgumentException(
                    $"The {parameterName} declaration at index {index} is null.",
                    parameterName
                );
            if (!types.Contains(type))
            {
                types.Add(type);
            }
        }

        types.Sort(static (left, right) => string.CompareOrdinal(left.FullName, right.FullName));
        return [.. types];
    }

    internal bool TryGet(
        Type effectType,
        [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out EffectHandler handler
    ) => _handlers.TryGetValue(effectType, out handler);

    private sealed class TypedHandler<TEffect>(IEffectHandler<TEffect> inner) : EffectHandler
        where TEffect : Effect
    {
        internal override Type EffectType => typeof(TEffect);

        internal override bool ReachesDead => inner.ReachesDead;

        internal override bool Apply(EffectContext context, Effect effect) => inner.Apply(context, (TEffect)effect);

        internal override CommandRejectionReason? Check(in EffectCheckContext context, Effect effect) =>
            inner.Check(in context, (TEffect)effect);
    }
}
