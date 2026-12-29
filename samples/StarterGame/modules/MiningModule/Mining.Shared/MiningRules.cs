using System.ComponentModel;
using CryBits.Content.Definitions;
using CryBits.Content.Definitions.Events;

namespace Mining.Shared;

/// <summary>Passes when the player's mining level is high enough.</summary>
/// <param name="Level">The lowest level that passes.</param>
public sealed record MiningLevelCondition([property: Description("The lowest mining level that passes.")] int Level)
    : Condition
{
    /// <inheritdoc />
    public override string Type => "mygame.mining_level";

    /// <inheritdoc />
    public override string Describe() => $"Mining level {Level} or higher";
}

/// <summary>An event step that gives the player mining experience.</summary>
/// <param name="Experience">The experience given.</param>
public sealed record TrainMiningCommand([property: Description("The mining experience given.")] int Experience)
    : EventCommand;
