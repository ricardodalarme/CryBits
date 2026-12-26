namespace CryBits.Client.Startup;

/// <summary>What the player, or a tool, asks of the game window.</summary>
public sealed record PlayOptions
{
    /// <summary>An account to log in with at start.</summary>
    public string? User { get; init; }

    /// <summary>The password of <see cref="User"/>.</summary>
    public string? Password { get; init; }

    /// <summary>A character of <see cref="User"/> to enter the game with at start.</summary>
    public string? Character { get; init; }

    /// <summary>A PNG to write before closing.</summary>
    public string? Screenshot { get; init; }

    /// <summary>Seconds before the screenshot is written and the program closes.</summary>
    public double ScreenshotAfter { get; init; } = 3;

    /// <summary>A window to open once the game is entered, for screenshots.</summary>
    public string? Open { get; init; }

    /// <summary>A file of input to play, as <see cref="Script.ScriptPlayer"/> reads it.</summary>
    public string? Script { get; init; }

    /// <summary>Whether an agent drives the window through standard input, one command per line.</summary>
    public bool Agent { get; init; }

    /// <summary>Sound and music volume from 0 to 1; 0 is silent. <c>M</c> mutes while playing.</summary>
    public float Volume { get; init; } = 0.7f;
}
