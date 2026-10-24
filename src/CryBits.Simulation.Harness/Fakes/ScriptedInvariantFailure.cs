using CryBits.Core.Ids;
using CryBits.Core.Time;
using CryBits.Simulation.Harness.Invariants;
using System.Globalization;

namespace CryBits.Simulation.Harness.Fakes;

/// <summary>
/// An invariant failure hook that fires once, at a configured tick.
/// </summary>
/// <remarks>
/// The hook exists to prove the per-tick check is wired and that a failure is reported with its category,
/// tick, entity, and message. It is deterministic: the same tick always produces the same violation, and every
/// other tick produces none.
/// </remarks>
public sealed class ScriptedInvariantFailure : IInvariantFailureHook
{
    /// <summary>Initializes a scripted failure.</summary>
    /// <param name="tick">The tick the synthetic violation is reported at.</param>
    /// <param name="message">The message the violation carries.</param>
    /// <param name="code">The category, or <see cref="InvariantCode.Injected"/> for the default.</param>
    /// <param name="entity">The entity the violation names, or <see cref="EntityHandle.None"/>.</param>
    public ScriptedInvariantFailure(
        Tick tick,
        string message,
        InvariantCode code = InvariantCode.Injected,
        EntityHandle entity = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        Tick = tick;
        Message = message;
        Code = code;
        Entity = entity;
    }

    /// <summary>Gets the tick the synthetic violation is reported at.</summary>
    public Tick Tick { get; }

    /// <summary>Gets the category of the synthetic violation.</summary>
    public InvariantCode Code { get; }

    /// <summary>Gets the entity the synthetic violation names.</summary>
    public EntityHandle Entity { get; }

    /// <summary>Gets the message of the synthetic violation.</summary>
    public string Message { get; }

    /// <inheritdoc />
    public bool TryCreateViolation(Tick tick, out InvariantViolation violation)
    {
        if (tick != Tick)
        {
            violation = default;
            return false;
        }

        violation = new InvariantViolation(
            Code,
            tick,
            Entity,
            string.Create(CultureInfo.InvariantCulture, $"injected failure: {Message}"));

        return true;
    }
}
