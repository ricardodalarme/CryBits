using System.Diagnostics;
using CryBits.Content.Pipeline;
using CryBits.Core.Ids;
using Spectre.Console;
using Spectre.Console.Cli;

namespace CryBits.Cli.Commands;

/// <summary>Builds the Android or iOS app of a game that lists that platform.</summary>
public sealed class AppCommand : AsyncCommand<AppSettingsOptions>
{
    private readonly ContentBuildService _builds;
    private readonly IAnsiConsole _console;

    /// <summary>Creates the command.</summary>
    /// <param name="builds">The local build service.</param>
    /// <param name="console">The output console.</param>
    public AppCommand(ContentBuildService builds, IAnsiConsole console)
    {
        _builds = builds;
        _console = console;
    }

    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(
        CommandContext context,
        AppSettingsOptions settings,
        CancellationToken cancellationToken
    )
    {
        var source = Path.GetFullPath(settings.Path);
        PhoneAppPlan plan;
        try
        {
            plan = PhoneAppPlan.Create(ProjectSettings.Read(source), settings.Platform);
        }
        catch (InvalidDataException exception)
        {
            return Fail(exception.Message);
        }

        if (plan.Platform == ProjectSettings.Ios && !OperatingSystem.IsMacOS())
        {
            return Fail("An iOS app can only be built on a Mac with Xcode.");
        }

        var engine = EngineRoot();
        if (engine is null)
        {
            return Fail("Phone apps are built from the engine's source, which was not found.");
        }

        var workload = plan.Platform;
        var installed = await RunAsync(engine, ["workload", "list"], capture: true, cancellationToken)
            .ConfigureAwait(false);
        if (!installed.Output.Split('\n').Any(line => line.StartsWith(workload + " ", StringComparison.Ordinal)))
        {
            return Fail(
                $"The .NET {workload} workload is missing. Install it with: dotnet workload install {workload}"
            );
        }

        var work = Directory.CreateTempSubdirectory("crybits-app-").FullName;
        try
        {
            if (settings.Content is { } content)
            {
                var bundle = Path.Combine(content, ContentBuildService.GameBundleFileName);
                if (!File.Exists(bundle))
                {
                    return Fail($"'{content}' holds no built game. Give the folder 'build --output' wrote.");
                }

                File.Copy(bundle, Path.Combine(work, ContentBuildService.GameBundleFileName));
            }
            else
            {
                var outcome = _builds.Build(
                    source,
                    ContentBuildService.DefaultAssetRoot(source),
                    work,
                    ContentRevision.Empty
                );
                _console.WriteLine(CliOutput.Format(outcome, json: false));
                if (outcome.ExitCode != 0)
                {
                    return outcome.ExitCode;
                }
            }

            var modules = Path.Combine(settings.Content ?? work, "modules");
            if (Directory.Exists(modules))
            {
                return Fail("This game has compiled modules, which a phone app cannot load yet.");
            }

            await File.WriteAllTextAsync(
                    Path.Combine(work, Client.Startup.PackagedGame.ConnectionFileName),
                    plan.ConnectionJson(),
                    cancellationToken
                )
                .ConfigureAwait(false);

            var artifacts = Path.Combine(engine, "artifacts", "mobile");
            var built = await RunAsync(
                    engine,
                    plan.BuildArguments(work, artifacts, settings.Release, settings.Device),
                    capture: false,
                    cancellationToken
                )
                .ConfigureAwait(false);
            return built.ExitCode != 0
                ? Fail("The app did not build. The errors are above.")
                : Deliver(plan, artifacts, settings);
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    private int Deliver(PhoneAppPlan plan, string artifacts, AppSettingsOptions settings)
    {
        var android = plan.Platform == ProjectSettings.Android;
        var binaries = new DirectoryInfo(
            Path.Combine(artifacts, "bin", Path.GetFileNameWithoutExtension(plan.Project))
        );
        var pattern = android ? "*-Signed.apk" : "*.app";
        var app = (
            android
                ? binaries.EnumerateFiles(pattern, SearchOption.AllDirectories).Cast<FileSystemInfo>()
                : binaries.EnumerateDirectories(pattern, SearchOption.AllDirectories)
        )
            .OrderByDescending(found => found.LastWriteTimeUtc)
            .FirstOrDefault();
        if (app is null)
        {
            return Fail($"The build finished but left no {pattern} under {binaries.FullName}.");
        }

        var output = Path.GetFullPath(settings.Output);
        Directory.CreateDirectory(output);
        var target = Path.Combine(output, plan.Settings.App!.Id + (android ? ".apk" : ".app"));
        if (app is DirectoryInfo folder)
        {
            if (Directory.Exists(target))
            {
                Directory.Delete(target, recursive: true);
            }

            foreach (var file in folder.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                var copy = Path.Combine(target, Path.GetRelativePath(folder.FullName, file.FullName));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                file.CopyTo(copy);
            }
        }
        else
        {
            File.Copy(app.FullName, target, overwrite: true);
        }

        _console.WriteLine("App: " + target);
        return 0;
    }

    private int Fail(string message)
    {
        _console.WriteLine("error: " + message);
        return 1;
    }

    // The crybits program sits inside the engine's artifacts folder.
    private static string? EngineRoot()
    {
        for (var at = new DirectoryInfo(AppContext.BaseDirectory); at is not null; at = at.Parent)
        {
            if (File.Exists(Path.Combine(at.FullName, "CryBits.slnx")))
            {
                return at.FullName;
            }
        }

        return null;
    }

    private static async Task<(int ExitCode, string Output)> RunAsync(
        string folder,
        IReadOnlyList<string> arguments,
        bool capture,
        CancellationToken cancellationToken
    )
    {
        // The dotnet that runs this program, so a private SDK keeps its own workloads.
        var current = Environment.ProcessPath;
        var dotnet = Path.GetFileNameWithoutExtension(current) == "dotnet" ? current! : "dotnet";
        var start = new ProcessStartInfo(dotnet, arguments)
        {
            WorkingDirectory = folder,
            RedirectStandardOutput = capture,
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException("dotnet did not start.");
        var output = capture
            ? await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false)
            : string.Empty;
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return (process.ExitCode, output);
    }
}
