using System.Diagnostics;

namespace CryBits.EndToEnd.Tests;

/// <summary>
/// The real client program, in a window, driven through its screens by mouse and keyboard input. It needs a
/// display, so it runs only when <c>CRYBITS_WINDOW_TESTS=1</c>.
/// </summary>
public sealed class WindowScriptTests
{
    [Fact]
    public async Task A_player_registers_creates_a_character_and_plays()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("CRYBITS_WINDOW_TESTS") == "1",
            "Set CRYBITS_WINDOW_TESTS=1 on a machine with a display."
        );
        var ct = TestContext.Current.CancellationToken;
        await using var server = await OnlineTwoPlayerTests.Server.StartAsync(ct);

        var scriptPath = Path.GetTempFileName();
        try
        {
            File.WriteAllText(
                scriptPath,
                """
                screen Login
                click RegisterButton
                screen Register
                type hero{id}
                click Password
                type password123
                click Confirm
                type password123
                key Enter
                screen Characters
                click CharacterName
                type Hero{id}
                click CreateButton
                screen Hud
                wait 1
                key I
                wait 0.5
                quit
                """
            );

            using var client = Process.Start(
                new ProcessStartInfo("dotnet")
                {
                    ArgumentList =
                    {
                        Path.Combine(AppContext.BaseDirectory, "CryBits.Client.Desktop.dll"),
                        "--game",
                        server.Game,
                        "--server",
                        server.Address,
                        "--login-port",
                        server.LoginAddress.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        "--volume",
                        "0",
                        "--script",
                        scriptPath,
                    },
                    RedirectStandardError = true,
                }
            )!;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(90));
            try
            {
                var errors = await client.StandardError.ReadToEndAsync(deadline.Token);
                await client.WaitForExitAsync(deadline.Token);
                Assert.True(client.ExitCode == 0, errors);
            }
            finally
            {
                if (!client.HasExited)
                {
                    client.Kill();
                }
            }
        }
        finally
        {
            File.Delete(scriptPath);
        }
    }
}
