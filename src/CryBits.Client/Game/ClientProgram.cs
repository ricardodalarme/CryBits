using CryBits.Client.Startup;

namespace CryBits.Client.Game;

/// <summary>Opens the game window; the client program only calls this.</summary>
public static class ClientProgram
{
    /// <summary>
    /// The game of a program that runs its own loop, such as a phone app, where <c>Run</c> returns at once.
    /// </summary>
    /// <param name="client">The client to play.</param>
    /// <param name="options">What the player or a tool asks of the window.</param>
    /// <param name="window">The window of the program the game runs in.</param>
    /// <returns>The game, not yet running.</returns>
    public static Microsoft.Xna.Framework.Game Create(ClientGraph client, PlayOptions options, IGameWindow window)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(window);
        return new CryBitsGame(client, options, window);
    }

    /// <summary>Plays until the window closes.</summary>
    /// <param name="client">The client to play.</param>
    /// <param name="options">What the player or a tool asks of the window.</param>
    /// <param name="window">The window of the program the game runs in.</param>
    /// <returns>The process exit code: 0, or 1 when the script failed.</returns>
    public static int Run(ClientGraph client, PlayOptions options, IGameWindow window)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(window);

        foreach (var warning in client.Modules.Warnings)
        {
            Console.Error.WriteLine("Module warning: " + warning);
        }

        using var game = new CryBitsGame(client, options, window);
        game.Run();
        if (game.ScriptFailure is { } failure)
        {
            Console.Error.WriteLine(failure);
            return 1;
        }

        return 0;
    }
}
