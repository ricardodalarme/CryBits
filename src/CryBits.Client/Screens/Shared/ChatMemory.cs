namespace CryBits.Client.Screens.Shared;

/// <summary>
/// What the chat box remembers of the character being played. It is a part of the
/// <see cref="GameSession"/>, so the next character starts without it.
/// </summary>
public sealed class ChatMemory
{
    internal List<(string Text, (string Shown, int Slot)[] Links)> Sent { get; } = [];

    internal List<(string Shown, int Slot)> Links { get; } = [];

    internal int Recall { get; set; }

    internal string Pending { get; set; } = string.Empty;

    /// <summary>Who wrote the last private line to this player, for <c>/r</c>.</summary>
    public string LastWhisperer { get; set; } = string.Empty;

    /// <summary>Who the private conversation is with: where the private tab writes.</summary>
    public string Partner { get; set; } = string.Empty;
}
