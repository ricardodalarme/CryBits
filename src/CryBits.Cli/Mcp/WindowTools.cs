using System.ComponentModel;
using System.Globalization;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace CryBits.Cli.Mcp;

/// <summary>Tools that use the real game window: look, act, look again.</summary>
[McpServerToolType]
public sealed class WindowTools(PlaySession game)
{
    private const string Steps =
        "Commands run in order, stopping at the first that fails. click W | hover W | drag W W (W is a widget name from the list, name:index for a row or slot, or x,y in window pixels) | "
        + "type text | key Name (I, Enter, Escape, Back, Tab...) | hold Keys seconds (walk with hold W 1.5, run with hold LeftShift+D 1) | wait seconds | "
        + "screen Login/Characters/Hud (waits for it) | expect Widget text | size 1600x900. Empty only looks.";

    [McpServerTool(Name = "open_window"), Description("Open a real game window against the running game (start_game first) and look at it. With a player, that headless player leaves and the window logs in as them; without, the window shows the login screen. Returns every visible widget, layout problems, nearby characters and a picture.")]
    public Task<IEnumerable<ContentBlock>> OpenWindow(
        [Description("A joined character name, or empty for the login screen")] string player = "",
        [Description("Window size")] string size = "1280x720",
        CancellationToken cancellationToken = default) => Run(async () =>
    {
        string server = string.Create(CultureInfo.InvariantCulture, $"127.0.0.1:{game.Server.Port}");
        string program = await game.Repository.BuildAsync("CryBits.Client.App", cancellationToken).ConfigureAwait(false);
        List<string> arguments = ["--server", server, "--size", size, "--volume", "0"];
        string name = string.Empty;
        if (player.Length > 0)
        {
            Player who = game.Find(player);
            name = who.Name;
            arguments.AddRange(["--user", who.Account, "--password", Player.Password, "--character", name]);
        }

        game.CloseWindow(player);
        if (name.Length > 0)
        {
            await game.LeaveAsync(name).ConfigureAwait(false);

            // The server frees the character once its save is stored.
            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
        }

        ClientWindow window = game.OpenWindow(player, ClientWindow.Start(program, game.Server.Folder, arguments, name));
        return await UseAsync(window, [name.Length > 0 ? "screen Hud" : "screen Login"], true, cancellationToken).ConfigureAwait(false);
    });

    [McpServerTool(Name = "use_window"), Description("Act in an open game window as a person would and look at the result. " + Steps)]
    public Task<IEnumerable<ContentBlock>> UseWindow(
        [Description("The steps")] string[] steps,
        [Description("The player the window was opened with, or empty")] string player = "",
        [Description("Whether to return a picture too")] bool picture = true,
        CancellationToken cancellationToken = default) =>
        Run(() => UseAsync(game.Window(player), steps, picture, cancellationToken));

    [McpServerTool(Name = "close_window"), Description("Close a game window. Its player returns as a headless player.")]
    public Task<string> CloseWindow(
        [Description("The player the window was opened with, or empty")] string player = "",
        CancellationToken cancellationToken = default) => Run(async () =>
    {
        string name = game.Window(player).Player;
        game.CloseWindow(player);
        if (name.Length > 0)
        {
            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
            await game.JoinAsync(name, register: false, cancellationToken).ConfigureAwait(false);
        }

        return "closed";
    });

    private static async Task<IEnumerable<ContentBlock>> UseAsync(
        ClientWindow window,
        string[] steps,
        bool picture,
        CancellationToken cancellationToken)
    {
        (string? Error, string Text) seen = (null, string.Empty);
        foreach (string step in steps.Length == 0 ? ["look"] : steps)
        {
            seen = await window.SendAsync(step, cancellationToken).ConfigureAwait(false);
            if (seen.Error is not null)
            {
                break;
            }
        }

        var content = new List<ContentBlock>();
        if (picture)
        {
            File.Delete(window.PicturePath);
            var after = await window.SendAsync("screenshot " + window.PicturePath, cancellationToken).ConfigureAwait(false);
            seen = (seen.Error ?? after.Error, after.Text);
        }

        content.Add(new TextContentBlock { Text = (seen.Error is null ? string.Empty : $"FAILED: {seen.Error}\n") + seen.Text });
        if (picture && File.Exists(window.PicturePath))
        {
            content.Add(ImageContentBlock.FromBytes(
                await File.ReadAllBytesAsync(window.PicturePath, cancellationToken).ConfigureAwait(false),
                "image/png"));
        }

        return content;
    }

    // The SDK hides exception text from the client unless it is an McpException, and the agent needs it.
    private static async Task<T> Run<T>(Func<Task<T>> tool)
    {
        try
        {
            return await tool().ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidOperationException or IOException or InvalidDataException)
        {
            throw new McpException(exception.Message);
        }
    }
}
