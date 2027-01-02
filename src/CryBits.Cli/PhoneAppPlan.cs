using System.Text.Json.Nodes;
using CryBits.Client.Startup;
using CryBits.Content.Pipeline;

namespace CryBits.Cli;

/// <summary>What building one phone app of a game takes, worked out before anything is built.</summary>
/// <param name="Platform"><see cref="ProjectSettings.Android"/> or <see cref="ProjectSettings.Ios"/>.</param>
/// <param name="Settings">The game's settings.</param>
public sealed record PhoneAppPlan(string Platform, ProjectSettings Settings)
{
    /// <summary>The program project of this platform, relative to the engine's root.</summary>
    public string Project =>
        Platform == ProjectSettings.Android
            ? "src/CryBits.Client.Android/CryBits.Client.Android.csproj"
            : "src/CryBits.Client.iOS/CryBits.Client.iOS.csproj";

    /// <summary>Plans a build, refusing a platform the game does not list.</summary>
    /// <param name="settings">The game's settings.</param>
    /// <param name="platform">The platform asked for.</param>
    /// <returns>The plan.</returns>
    /// <exception cref="InvalidDataException">The game cannot be built for the platform, and why.</exception>
    public static PhoneAppPlan Create(ProjectSettings settings, string platform)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (platform is not (ProjectSettings.Android or ProjectSettings.Ios))
        {
            throw new InvalidDataException($"'{platform}' is not a phone platform. Use android or ios.");
        }

        if (!settings.Supports(platform))
        {
            throw new InvalidDataException(
                $"This game does not list '{platform}'. Add it to 'platforms' in {ProjectSettings.FileName} to build it."
            );
        }

        if (settings.App is not { Id.Length: > 0, Name.Length: > 0 })
        {
            throw new InvalidDataException($"A phone app needs 'app.id' and 'app.name' in {ProjectSettings.FileName}.");
        }

        if (settings.Server is not { Host.Length: > 0 })
        {
            throw new InvalidDataException($"A phone app needs 'server.host' in {ProjectSettings.FileName}.");
        }

        return new PhoneAppPlan(platform, settings);
    }

    /// <summary>The <see cref="PackagedGame.ConnectionFileName"/> the app carries.</summary>
    public string ConnectionJson()
    {
        var server = Settings.Server!;
        return new JsonObject
        {
            ["host"] = server.Host,
            ["port"] = server.Port,
            ["loginPort"] = server.LoginPort,
            ["loginHost"] = server.LoginHost,
            ["pin"] = server.Pin,
            ["certificateAuthority"] = server.CertificateAuthority,
            ["zone"] = server.Zone,
        }.ToJsonString();
    }

    /// <summary>The arguments of the <c>dotnet</c> command that builds the app.</summary>
    /// <param name="game">The folder holding the built content and connection file.</param>
    /// <param name="artifacts">Where the build writes, apart from the desktop build.</param>
    /// <param name="release">Whether to build for players instead of for trying.</param>
    /// <param name="device">For iOS, whether to build for an iPhone instead of the simulator.</param>
    /// <returns>The arguments.</returns>
    public IReadOnlyList<string> BuildArguments(string game, string artifacts, bool release, bool device)
    {
        var app = Settings.App!;
        var minimum =
            Platform == ProjectSettings.Android
                ? (Settings.AndroidApp ?? new AndroidSettings()).MinimumVersion.ToString(
                    System.Globalization.CultureInfo.InvariantCulture
                )
                : (Settings.IosApp ?? new IosSettings()).MinimumVersion;
        List<string> arguments =
        [
            "build",
            Project,
            "--nologo",
            "-c",
            release ? "Release" : "Debug",
            $"-p:ArtifactsPath={artifacts}",
            $"-p:CryBitsGame={game}",
            $"-p:ApplicationId={app.Id}",
            $"-p:ApplicationTitle={app.Name}",
            $"-p:ApplicationDisplayVersion={app.Version}",
            $"-p:SupportedOSPlatformVersion={minimum}",
        ];
        if (Platform == ProjectSettings.Ios)
        {
            arguments.Add("-r");
            arguments.Add(device ? "ios-arm64" : "iossimulator-arm64");
        }

        return arguments;
    }
}
