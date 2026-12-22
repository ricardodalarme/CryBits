namespace CryBits.Content.Definitions;

/// <summary>
/// Base type of every content effect: one immutable change applied to a target by the simulation.
/// </summary>
/// <remarks>
/// <para>
/// Effects are an open set. Modules add kinds by deriving a record from this type and registering its
/// JSON discriminator with <see cref="EffectRegistry"/>, so no <c>switch</c> over a closed enum owns
/// the vocabulary (ADR-067). Each concrete record exposes its discriminator through <see cref="Type"/>.
/// </para>
/// <para>
/// The source of an application is runtime state, not authored data: a content effect only describes
/// what happens to its target. The simulation carries the applying entity on
/// <c>CryBits.Simulation.Effects.EffectRequest</c> and on the applied fact so kill credit and logs
/// attribute every outcome to the entity that caused it.
/// </para>
/// </remarks>
public abstract record Effect
{
    /// <summary>The stable JSON discriminator and registry name of the effect kind.</summary>
    public abstract string Type { get; }
}
