using System.Globalization;
using CryBits.Client.Startup;

namespace CryBits.Client.Desktop;

/// <summary>What the command line asks for.</summary>
public sealed record LaunchOptions
{
    /// <summary>The compiled game folder.</summary>
    public string Game { get; init; } = "artifacts/game";

    /// <summary>The server host.</summary>
    public string Host { get; init; } = "127.0.0.1";

    /// <summary>The server port.</summary>
    public int Port { get; init; } = 7777;

    /// <summary>The server's TLS login port.</summary>
    public int LoginPort { get; init; } = 7778;

    /// <summary>The certificate fingerprint the server owner gave, or <see langword="null"/> to use the saved one.</summary>
    public string? Pin { get; init; }

    /// <summary>Whether the server has a certificate from a public authority instead of a pinned one.</summary>
    public bool CertificateAuthority { get; init; }

    /// <summary>The file of trusted server fingerprints, or <see langword="null"/> for <see cref="DefaultPinStore"/>.</summary>
    public string? PinStore { get; init; }

    /// <summary>The trusted server file in the user's own application data folder.</summary>
    public static string DefaultPinStore =>
        Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolderOption.DoNotVerify
            ),
            "CryBits",
            "trusted-servers.txt"
        );

    /// <summary>The zone to enter.</summary>
    public Guid Zone { get; init; } = Guid.Parse("9f1c2a4e-7b3d-4c5a-8e6f-0a1b2c3d4e5f");

    /// <summary>The window size.</summary>
    public (int Width, int Height) Size { get; init; } = (1280, 720);

    /// <summary>What the player or a tool asks of the game window.</summary>
    public PlayOptions Play { get; init; } = new();

    /// <summary>Whether the client starts a local server program and plays alone over loopback.</summary>
    public bool SinglePlayer { get; init; }

    /// <summary>The SQLite file a single-player game saves to, or <see langword="null"/> for the default beside the game.</summary>
    public string? Database { get; init; }

    /// <summary>The built server program to start in single-player, or <see langword="null"/> to find it.</summary>
    public string? ServerProgram { get; init; }

    /// <summary>The usage text.</summary>
    public const string Usage =
        "CryBits.Client --game <folder> --server <host:port> [--login-port 7778] [--pin <fingerprint> | --trust-ca] [--pin-store <file>] [--zone <guid>] [--size 1280x720] "
        + "[--single-player [--database <file>] [--server-program <dll>]] "
        + "[--user <name> --password <text> [--character <name>]] [--screenshot <file.png> [--after <seconds>] [--open <window>]] [--script <file>] [--agent stdio] [--volume 0..1]";

    /// <summary>Reads the command line, or plays the game that comes with a download when there is none.</summary>
    /// <param name="args">The arguments.</param>
    /// <param name="programDirectory">The folder of the client program.</param>
    /// <returns>The options.</returns>
    /// <exception cref="ArgumentException">An argument is unknown or malformed.</exception>
    public static LaunchOptions ForProgram(IReadOnlyList<string> args, string programDirectory)
    {
        ArgumentNullException.ThrowIfNull(args);

        var bundled = Path.Combine(programDirectory, "game");
        return args.Count == 0 && Directory.Exists(bundled)
            ? new LaunchOptions { Game = bundled, SinglePlayer = true }
            : Parse(args);
    }

    /// <summary>Reads the command line.</summary>
    /// <param name="args">The arguments.</param>
    /// <returns>The options.</returns>
    /// <exception cref="ArgumentException">An argument is unknown or malformed.</exception>
    public static LaunchOptions Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var options = new LaunchOptions();
        for (var index = 0; index < args.Count; index++)
        {
            var name = args[index];
            if (name == "--single-player")
            {
                options = options with { SinglePlayer = true };
                continue;
            }

            if (name == "--trust-ca")
            {
                options = options with { CertificateAuthority = true };
                continue;
            }

            if (index + 1 >= args.Count)
            {
                throw new ArgumentException($"'{name}' needs a value. {Usage}");
            }

            var value = args[++index];
            options = name switch
            {
                "--game" => options with { Game = value },
                "--server" => options.WithServer(value),
                "--login-port" => options with { LoginPort = int.Parse(value, CultureInfo.InvariantCulture) },
                "--pin" => options with { Pin = value },
                "--pin-store" => options with { PinStore = value },
                "--zone" => options with { Zone = Guid.Parse(value) },
                "--size" => options with { Size = ParseSize(value) },
                "--user" => options with { Play = options.Play with { User = value } },
                "--password" => options with { Play = options.Play with { Password = value } },
                "--character" => options with { Play = options.Play with { Character = value } },
                "--screenshot" => options with { Play = options.Play with { Screenshot = value } },
                "--after" => options with
                {
                    Play = options.Play with { ScreenshotAfter = double.Parse(value, CultureInfo.InvariantCulture) },
                },
                "--open" => options with { Play = options.Play with { Open = value } },
                "--script" => options with { Play = options.Play with { Script = value } },
                "--agent" => value == "stdio"
                    ? options with
                    {
                        Play = options.Play with { Agent = true },
                    }
                    : throw new ArgumentException($"'--agent' takes 'stdio'. {Usage}"),
                "--database" => options with { Database = value },
                "--server-program" => options with { ServerProgram = value },
                "--volume" => options with
                {
                    Play = options.Play with { Volume = float.Parse(value, CultureInfo.InvariantCulture) },
                },
                _ => throw new ArgumentException($"Unknown option '{name}'. {Usage}"),
            };
        }

        return options;
    }

    private LaunchOptions WithServer(string value)
    {
        var colon = value.LastIndexOf(':', StringComparison.Ordinal);
        return colon < 0
            ? this with
            {
                Host = value,
            }
            : this with
            {
                Host = value[..colon],
                Port = int.Parse(value[(colon + 1)..], CultureInfo.InvariantCulture),
            };
    }

    private static (int, int) ParseSize(string value)
    {
        var parts = value.Split('x');
        return (int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture));
    }
}
