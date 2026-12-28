using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace CryBits.EndToEnd.Tests;

/// <summary>
/// The real client window kept busy for a long time while its memory is sampled. It needs a display and takes
/// an hour, so it runs only when <c>CRYBITS_LONGRUN_TESTS=1</c>. <c>CRYBITS_LONGRUN_MINUTES</c> changes the
/// length and <c>CRYBITS_LONGRUN_REPORT</c> names a file that gets one line per sample.
/// </summary>
public sealed class MemoryLongRunTests
{
    /// <summary>How much the working set of the last part of the run may exceed that of the first.</summary>
    private const double AllowedGrowthMegabytes = 60;

    // One round of ordinary play: walking, every window and resizing. No full screen: it takes over the display
    // of whoever is using the computer.
    private static readonly string[] Round =
    [
        "hold D 2",
        "hold S 2",
        "hold A 2",
        "hold W 2",
        "key I",
        "wait 2",
        "key I",
        "key C",
        "wait 2",
        "key C",
        "key Q",
        "key Space",
        "size 1600x900",
        "wait 2",
        "size 640x360",
        "wait 2",
        "size 1280x720",
        "hold D 2",
        "hold A 2",
        "key Enter",
        "type still here",
        "key Enter",
        "wait 5",
    ];

    [Fact]
    public async Task The_client_does_not_grow_while_it_is_played()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable("CRYBITS_LONGRUN_TESTS") == "1",
            "Set CRYBITS_LONGRUN_TESTS=1 on a machine with a display."
        );
        var ct = TestContext.Current.CancellationToken;
        var length = TimeSpan.FromMinutes(
            double.Parse(
                Environment.GetEnvironmentVariable("CRYBITS_LONGRUN_MINUTES") ?? "60",
                CultureInfo.InvariantCulture
            )
        );
        var report = Environment.GetEnvironmentVariable("CRYBITS_LONGRUN_REPORT");
        await using var server = await OnlineTwoPlayerTests.Server.StartAsync(ct);

        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (
            var argument in (string[])
                [
                    Path.Combine(AppContext.BaseDirectory, "CryBits.Client.Desktop.dll"),
                    "--game",
                    server.Game,
                    "--server",
                    server.Address,
                    "--volume",
                    "0",
                    "--agent",
                    "stdio",
                ]
        )
        {
            start.ArgumentList.Add(argument);
        }

        using var client = Process.Start(start)!;
        client.ErrorDataReceived += static (_, _) => { };
        client.BeginErrorReadLine();
        try
        {
            foreach (
                var step in (string[])
                    [
                        "screen Login",
                        "click RegisterButton",
                        "screen Register",
                        "type longrun1",
                        "click Password",
                        "type password123",
                        "click Confirm",
                        "type password123",
                        "key Enter",
                        "screen Login",
                        "click Username",
                        "type longrun1",
                        "click Password",
                        "type password123",
                        "key Enter",
                        "screen Characters",
                        "click CharacterName",
                        "type Longrun",
                        "click CreateButton",
                        "screen Hud",
                    ]
            )
            {
                await StepAsync(client, step, ct);
            }

            var samples = new List<(double Minute, double Megabytes)>();
            var run = Stopwatch.StartNew();
            var next = TimeSpan.Zero;
            var rounds = 0;
            while (run.Elapsed < length)
            {
                foreach (var step in Round)
                {
                    await StepAsync(client, step, ct);
                    if (run.Elapsed >= next)
                    {
                        next += TimeSpan.FromMinutes(1);
                        client.Refresh();
                        var sample = (run.Elapsed.TotalMinutes, client.WorkingSet64 / 1048576.0);
                        samples.Add(sample);
                        if (report is not null)
                        {
                            await File.AppendAllTextAsync(
                                report,
                                string.Create(
                                    CultureInfo.InvariantCulture,
                                    $"minute {sample.TotalMinutes:0.0} working set {sample.Item2:0.0} MB rounds {rounds}\n"
                                ),
                                ct
                            );
                        }
                    }
                }

                rounds++;
            }

            // The first minutes load textures and warm the runtime up, so they are not the starting point.
            var warm = Math.Min(5, length.TotalMinutes / 4);
            var window = Math.Min(10, length.TotalMinutes / 4);
            var early = Median(samples.Where(s => s.Minute >= warm).Take(Math.Max(1, (int)window)));
            var late = Median(samples.Where(s => s.Minute >= length.TotalMinutes - window));
            var verdict = string.Create(
                CultureInfo.InvariantCulture,
                $"early {early:0.0} MB, late {late:0.0} MB, rounds {rounds}"
            );
            if (report is not null)
            {
                await File.AppendAllTextAsync(report, verdict + "\n", ct);
            }

            Assert.True(late - early <= AllowedGrowthMegabytes, verdict);
        }
        finally
        {
            if (!client.HasExited)
            {
                client.Kill();
            }
        }
    }

    private static double Median(IEnumerable<(double Minute, double Megabytes)> samples)
    {
        var ordered = samples.Select(static s => s.Megabytes).Order().ToArray();
        return ordered.Length == 0 ? 0 : ordered[ordered.Length / 2];
    }

    private static async Task StepAsync(Process client, string step, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        await client.StandardInput.WriteLineAsync(step.AsMemory(), deadline.Token);
        await client.StandardInput.FlushAsync(deadline.Token);
        while (await client.StandardOutput.ReadLineAsync(deadline.Token) is { } line)
        {
            if (line.StartsWith("@agent ", StringComparison.Ordinal))
            {
                var error = (string?)JsonNode.Parse(line["@agent ".Length..])!["error"];
                Assert.True(error is null, $"'{step}': {error}");
                return;
            }
        }

        Assert.Fail($"The client closed at '{step}'.");
    }
}
