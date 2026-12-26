using CryBits.Contracts.Modules;

namespace CryBits.Gameplay.Shared.Events;

/// <summary>Read on, or answer, the line a map event shows.</summary>
/// <param name="Step">The step.</param>
/// <param name="Choice">The choice.</param>
[Command("rpg.event_answer")]
public readonly partial record struct AnswerEvent(int Step, int Choice)
{
    /// <summary>The choice that only reads on.</summary>
    public const int Continue = -1;
}
