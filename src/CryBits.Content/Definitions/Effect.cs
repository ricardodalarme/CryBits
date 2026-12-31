using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace CryBits.Content.Definitions;

/// <summary>Who an <see cref="Effect"/> applies to when resolved by the effect system.</summary>
public enum EffectTarget
{
    /// <summary>The request's explicit target entity (default).</summary>
    Target = 0,

    /// <summary>The entity that triggered or used the effect.</summary>
    Self = 1,

    /// <summary>Every living enemy within <see cref="Effect.AreaRadiusTiles"/> of the user.</summary>
    AreaEnemies = 2,

    /// <summary>Every living ally within <see cref="Effect.AreaRadiusTiles"/> of the user.</summary>
    AreaAllies = 3,

    /// <summary>Every living entity within <see cref="Effect.AreaRadiusTiles"/> of the user.</summary>
    AreaAll = 4,

    /// <summary>Every living member of the user's party in the same zone.</summary>
    Party = 5,
}

/// <summary>
/// Base type of every content effect: one immutable change applied to a target by the simulation.
/// </summary>
/// <remarks>
/// <para>
/// Effects are an open set. Modules add kinds by deriving a record from this type and registering its
/// JSON discriminator with <see cref="ContentVocabulary"/>, so no <c>switch</c> over a closed enum owns
/// the vocabulary (ADR-067). Each concrete record exposes its discriminator through <see cref="Type"/>.
/// </para>
/// <para>
/// Every effect optionally supports <see cref="Target"/>, <see cref="AreaRadiusTiles"/>,
/// <see cref="ChancePercent"/>, <see cref="AmountFormula"/>, and <see cref="Conditions"/>.
/// </para>
/// </remarks>
public abstract record Effect
{
    /// <summary>The stable JSON discriminator and registry name of the effect kind.</summary>
    public abstract string Type { get; }

    /// <summary>Who receives this effect when applied. Defaults to <see cref="EffectTarget.Target"/>.</summary>
    public EffectTarget Target { get; init; } = EffectTarget.Target;

    /// <summary>Radius in tiles when <see cref="Target"/> is an area target.</summary>
    [Form("Area radius", Unit = FormUnit.Tiles)]
    public int AreaRadiusTiles { get; init; }

    /// <summary>Deterministic seeded percentage chance (0..100) that this effect triggers. Defaults to 100.</summary>
    public int ChancePercent { get; init; } = 100;

    /// <summary>
    /// Optional integer <see cref="Formulas.Formula"/> text overriding the static amount on numeric effects.
    /// </summary>
    public string? AmountFormula { get; init; }

    /// <summary>Optional shared conditions that must hold before this effect applies.</summary>
    public ImmutableArray<Condition> Conditions
    {
        get;
        init => field = ContentArrays.Normalize(value);
    } = [];

    /// <summary>Optional delay in simulation ticks before this effect first triggers (0 = immediate).</summary>
    [Form("Delay", Unit = FormUnit.Ticks)]
    public int DelayTicks { get; init; }

    /// <summary>Optional number of additional times this effect repeats after the first pulse (0 = once).</summary>
    public int RepeatCount { get; init; }

    /// <summary>Simulation ticks between repeats when <see cref="RepeatCount"/> is positive.</summary>
    [Form("Repeat every", Unit = FormUnit.Ticks)]
    public int RepeatIntervalTicks { get; init; }

    /// <summary>Whether an event credits its player as the source of this effect.</summary>
    [JsonIgnore]
    public virtual bool EventCreditsUser => true;

    /// <summary>The amount shown with the applied effect fact, when the effect carries one.</summary>
    [JsonIgnore]
    public virtual long ReportAmount => 0;

    /// <summary>Returns this effect with <see cref="AmountFormula"/> resolved to <paramref name="value"/>.</summary>
    /// <param name="value">The formula result.</param>
    public virtual Effect WithAmount(long value) => this;
}
