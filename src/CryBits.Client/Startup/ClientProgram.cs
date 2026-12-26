using CryBits.Client.Game;

namespace CryBits.Client.Startup;

/// <summary>Opens the game window; the client program only calls this.</summary>
public static class ClientProgram
{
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
