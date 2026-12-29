namespace CryBits.Gameplay.Server.Events;

/// <summary>What happens to an event after one of its command handlers ran.</summary>
public enum EventCommandAction
{
    /// <summary>The event goes on to the next step in the same tick.</summary>
    Continue = 0,

    /// <summary>The event waits here until a later tick, or until its player answers.</summary>
    Wait = 1,

    /// <summary>The event stops.</summary>
    End = 2,
}

/// <summary>
/// What one event command handler reports to the running event: whether it goes on, waits or ends, and
/// the small state a waiting command keeps for itself.
/// </summary>
public readonly record struct EventCommandResult
{
    /// <summary>Creates a result that goes on to the next step.</summary>
    public EventCommandResult() { }

    /// <summary>What happens after the command.</summary>
    public EventCommandAction Action { get; init; }

    /// <summary>The small text saved for a command that waits; empty for most commands.</summary>
    public string State { get; init; } = string.Empty;

    /// <summary>Whether a waiting command moves to its next step before it waits.</summary>
    public bool Advance { get; init; }

    /// <summary>Whether the command has already changed something, which keeps its page from being checked again.</summary>
    public bool Applied { get; init; }

    /// <summary>Whether the world's event views show the waiting step, holding the player while it waits.</summary>
    public bool Pauses { get; init; }

    /// <summary>Whether the hold shows the step before it advances.</summary>
    public bool PauseBeforeAdvance { get; init; }

    /// <summary>Whether a paused step keeps the player still.</summary>
    public bool HoldsPlayer { get; init; }

    /// <summary>The offered answers while a question waits, or <c>-1</c> when it shows no question.</summary>
    public int PromptChoices { get; init; } = -1;

    /// <summary>Whether the command counts as something the player saw, for a chat command's cooldown.</summary>
    public bool MarksShown { get; init; } = true;

    /// <summary>Where a command jumps, or <see langword="null"/> to take the next step.</summary>
    public int? NextStep { get; init; }

    /// <summary>Goes on to the next step in the same tick.</summary>
    public static EventCommandResult Next => new() { Action = EventCommandAction.Continue, Advance = true };

    /// <summary>Goes on to the next step without counting as something the player saw.</summary>
    public static EventCommandResult NextSilent =>
        new()
        {
            Action = EventCommandAction.Continue,
            Advance = true,
            MarksShown = false,
        };

    /// <summary>Jumps to <paramref name="step"/> in the same tick.</summary>
    /// <param name="step">The step to go on at.</param>
    public static EventCommandResult NextAt(int step) =>
        new()
        {
            Action = EventCommandAction.Continue,
            Advance = true,
            NextStep = step,
            MarksShown = false,
        };

    /// <summary>Stops the event.</summary>
    public static EventCommandResult End => new() { Action = EventCommandAction.End, MarksShown = false };

    /// <summary>Waits at the same step and saves <paramref name="state"/> for its next look.</summary>
    /// <param name="state">The small text the command keeps.</param>
    /// <param name="hold">Whether the player stands still while waiting.</param>
    /// <param name="shown">Whether it counts as something the player saw.</param>
    public static EventCommandResult Wait(string? state = null, bool hold = false, bool shown = true) =>
        new()
        {
            Action = EventCommandAction.Wait,
            State = state ?? string.Empty,
            Pauses = true,
            HoldsPlayer = hold,
            MarksShown = shown,
        };

    /// <summary>Shows a question or a line with the offered choice bits and waits for the answer.</summary>
    /// <param name="choices">One bit for each offered choice; zero for a plain line.</param>
    /// <param name="shown">Whether it counts as something the player saw.</param>
    public static EventCommandResult Ask(int choices, bool shown = true) =>
        new()
        {
            Action = EventCommandAction.Wait,
            PromptChoices = choices,
            MarksShown = shown,
        };

    /// <summary>Waits one tick after moving to the next step, keeping the player still as asked.</summary>
    /// <param name="hold">Whether the player stands still while waiting.</param>
    /// <param name="shown">Whether it counts as something the player saw.</param>
    public static EventCommandResult PauseAfter(bool hold, bool shown = true) =>
        new()
        {
            Action = EventCommandAction.Wait,
            Advance = true,
            Pauses = true,
            HoldsPlayer = hold,
            MarksShown = shown,
        };

    /// <summary>Queues work for the rest of the tick and goes on from the next step on the next tick.</summary>
    /// <param name="hold">Whether the player stands still while waiting.</param>
    /// <param name="shown">Whether it counts as something the player saw.</param>
    public static EventCommandResult Queued(bool hold, bool shown = false) =>
        new()
        {
            Action = EventCommandAction.Wait,
            Advance = true,
            Applied = true,
            Pauses = true,
            PauseBeforeAdvance = true,
            HoldsPlayer = hold,
            MarksShown = shown,
        };

    /// <summary>Saves the same step without changing what is shown, as when a dead player waits to be up.</summary>
    /// <param name="shown">Whether it counts as something the player saw.</param>
    public static EventCommandResult HoldInPlace(bool shown = true) =>
        new() { Action = EventCommandAction.Wait, MarksShown = shown };
}
