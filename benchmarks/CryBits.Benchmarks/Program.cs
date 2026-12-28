using System.Globalization;
using System.Runtime.InteropServices;
using BenchmarkDotNet.Running;
using CryBits.Benchmarks.Load;

namespace CryBits.Benchmarks;

/// <summary>Command-line entry point of the CryBits benchmark and load harness.</summary>
public static class Program
{
    /// <summary>Runs the requested benchmark mode.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>Zero on success, non-zero when a budget check fails.</returns>
    public static async Task<int> Main(string[] args)
    {
        var mode = args.Length == 0 ? "--all" : args[0];
        switch (mode)
        {
            case "--all":
                await PrintLoadMatrixAsync(checkBudgets: false).ConfigureAwait(false);
                Console.WriteLine();
                Console.WriteLine(
                    "Micro benchmarks: dotnet run -c Release --project benchmarks/CryBits.Benchmarks -- --micro"
                );
                return 0;

            case "--check-budgets":
                return await PrintLoadMatrixAsync(checkBudgets: true).ConfigureAwait(false) ? 0 : 1;

            case "--micro":
                BenchmarkSwitcher
                    .FromAssembly(typeof(Program).Assembly)
                    .Run(args[1..] is { Length: > 0 } rest ? rest : ["--filter", "*"]);
                return 0;

            case "--help":
            case "-h":
                PrintUsage();
                return 0;

            default:
                Console.Error.WriteLine($"Unknown option '{mode}'.");
                PrintUsage();
                return 2;
        }
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Usage: CryBits.Benchmarks [--all | --check-budgets | --micro [BenchmarkDotNet args]]");
        Console.WriteLine("  --all            Run the load matrix and print the measured table.");
        Console.WriteLine(
            "  --check-budgets  Run the load matrix and fail on allocation, bandwidth, or large timing regressions."
        );
        Console.WriteLine(
            "  --micro          Run the BenchmarkDotNet micro benchmarks (tick, movement, combat, interest, snapshot, content)."
        );
    }

    private static async Task<bool> PrintLoadMatrixAsync(bool checkBudgets)
    {
        Console.WriteLine(Hardware());
        Console.WriteLine();
        Console.WriteLine(
            "| Players | Layout | tick p50 ms | tick p95 ms | tick p99 ms | tick max ms | alloc B/tick | bytes/player/tick | snaps/player/tick | save flush ms | saves |"
        );
        Console.WriteLine("|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|");

        var results = new List<LoadResult>();
        foreach (var scenario in LoadRunner.DefaultScenarios())
        {
            var result = await LoadRunner.RunAsync(scenario).ConfigureAwait(false);
            results.Add(result);
            Console.WriteLine(result.ToMarkdownRow());
            Console.Out.Flush();
        }

        Console.WriteLine();
        Console.WriteLine(
            string.Create(
                CultureInfo.InvariantCulture,
                $"Run on {Hardware()} at 30 Hz. Bytes/player/tick is the average snapshot payload per connected player per tick; save flush is the in-memory worker drain after the run."
            )
        );

        if (!checkBudgets)
        {
            return true;
        }

        return CheckBudgets(results);
    }

    private static bool CheckBudgets(List<LoadResult> results)
    {
        var failures = new List<string>();
        foreach (var result in results)
        {
            var budget = Budgets.For(result.Scenario.Players, result.Scenario.Clustered);
            Check("allocated B/tick", result.AllocatedBytesPerTick, budget.AllocatedBytesPerTick);
            Check("B/player/tick", result.SnapshotBytesPerPlayerPerTick, budget.SnapshotBytesPerPlayerPerTick);
            Check("tick p99 ms", result.TickP99Ms, budget.TickP99Ms);

            void Check(string measure, double actual, double limit)
            {
                if (actual > limit)
                {
                    failures.Add(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"{result.Scenario.Players} {result.Scenario.Layout}: {measure} {actual:F0} is above the budget of {limit:F0}."
                        )
                    );
                }
            }
        }

        if (failures.Count == 0)
        {
            Console.WriteLine("Budget check passed.");
            return true;
        }

        foreach (var failure in failures)
        {
            Console.Error.WriteLine("BUDGET FAILED: " + failure);
        }

        return false;
    }

    private static string Hardware()
    {
        var cpu = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER")
            ?? RuntimeInformation.ProcessArchitecture.ToString();
        var ram = "unknown";
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                using var process = System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo("sysctl", "-n hw.memsize")
                    {
                        RedirectStandardOutput = true,
                        UseShellExecute = false,
                    }
                );
                var text = process?.StandardOutput.ReadToEnd().Trim();
                if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var bytes))
                {
                    ram = string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024 * 1024):F0} GiB RAM");
                }
            }
        }
        catch
        {
            ram = "unknown";
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{RuntimeInformation.OSDescription}; {RuntimeInformation.ProcessArchitecture}; {cpu}; {ram}; .NET {Environment.Version}"
        );
    }
}
