namespace CryBits.Editor.Play;

/// <summary>The outcome of pressing Play.</summary>
/// <param name="Success">Whether the game started.</param>
/// <param name="Message">A human-readable summary.</param>
public sealed record EditorPlayOutcome(bool Success, string Message);
