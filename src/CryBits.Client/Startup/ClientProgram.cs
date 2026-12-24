using CryBits.Client.Game;
using CryBits.Client.Modules;
using CryBits.Contracts.Modules;

namespace CryBits.Client.Startup;

/// <summary>Runs the game client; the client program only calls this.</summary>
public static class ClientProgram
{
    /// <summary>Opens the game window and plays until it closes.</summary>
    /// <param name="args">The command line.</param>
    /// <returns>The process exit code: 0, or 1 when the launch or the script failed.</returns>
    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            LaunchOptions options = LaunchOptions.Parse(args);
            await using ClientGraph client = ClientGraph.Create(options);
            foreach (var warning in client.Modules.Warnings)
            {
                Console.Error.WriteLine("Module warning: " + warning);
            }

            using var game = new CryBitsGame(client, options);
            game.Run();
            if (game.ScriptFailure is { } failure)
            {
                Console.Error.WriteLine(failure);
                return 1;
            }

            return 0;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidDataException or IOException or FormatException or ModuleException or InvalidOperationException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }
}
