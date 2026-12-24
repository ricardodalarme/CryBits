namespace CryBits.Rendering.Views;

/// <summary>An animation a player started by name.</summary>
/// <param name="Name">The animation, or empty for none.</param>
/// <param name="StartTick">The server tick it started.</param>
public readonly record struct EmoteView(string Name, long StartTick);
