using CryBits.Content.Definitions;

namespace CryBits.Gameplay.Server.Effects;

/// <summary>
/// Applies one effect kind to the target of an <see cref="EffectContext"/>.
/// </summary>
/// <typeparam name="TEffect">The effect record type this handler handles.</typeparam>
/// <remarks>
/// A module adds an effect by implementing this interface and registering the handler in an
/// <see cref="EffectHandlerRegistry"/>. The handler returns <see langword="true"/> when the effect
/// was applied and should emit the applied fact, or <see langword="false"/> when a precondition such
/// as inventory room prevented it.
/// </remarks>
public interface IEffectHandler<TEffect>
    where TEffect : Effect
{
    /// <summary>Applies one effect.</summary>
    /// <param name="context">The tick-bound context with source, target, and the follow-up queue.</param>
    /// <param name="effect">The effect record to apply.</param>
    /// <returns><see langword="true"/> when the effect was applied.</returns>
    bool Apply(EffectContext context, TEffect effect);
}
