using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CryBits.Content.Pipeline;

/// <summary>
/// <c>project.json</c>: how a game is packaged. The file is optional; without it a game is a desktop game.
/// </summary>
/// <remarks>The server and client rules are in <c>rules.json</c>; nothing here changes how a game plays.</remarks>
public sealed record ProjectSettings
{
    /// <summary>The file in a game folder.</summary>
    public const string FileName = "project.json";

    /// <summary>The lowest Android version (API level) a game may ask for.</summary>
    public const int LowestAndroid = 29;

    /// <summary>The lowest iOS version a game may ask for.</summary>
    public const string LowestIos = "15.0";

    /// <summary>The Android platform name.</summary>
    public const string Android = "android";

    /// <summary>The iOS platform name.</summary>
    public const string Ios = "ios";

    /// <summary>Every platform a game can list.</summary>
    public static readonly ImmutableArray<string> KnownPlatforms = ["windows", "macos", "linux", Android, Ios];

    /// <summary>The platforms of a game that lists none.</summary>
    public static readonly ImmutableArray<string> DesktopPlatforms = ["windows", "macos", "linux"];

    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>The platforms the game is made for.</summary>
    public IReadOnlyList<string> Platforms { get; init; } = DesktopPlatforms;

    /// <summary>What a phone shows and identifies the app by.</summary>
    public AppSettings? App { get; init; }

    /// <summary>The server a packaged app connects to.</summary>
    public ServerSettings? Server { get; init; }

    /// <summary>Android choices.</summary>
    public AndroidSettings? AndroidApp { get; init; }

    /// <summary>iOS choices.</summary>
    public IosSettings? IosApp { get; init; }

    /// <summary>Whether the game lists a platform.</summary>
    /// <param name="platform">A name from <see cref="KnownPlatforms"/>.</param>
    public bool Supports(string platform) => Platforms.Contains(platform, StringComparer.Ordinal);

    /// <summary>The settings of a game folder; the defaults when it has no <see cref="FileName"/>.</summary>
    /// <param name="root">The game folder.</param>
    /// <returns>The settings.</returns>
    /// <exception cref="InvalidDataException">The file cannot be read or asks for something impossible.</exception>
    public static ProjectSettings Read(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        var file = Path.Combine(root, FileName);
        if (!File.Exists(file))
        {
            return new ProjectSettings();
        }

        ProjectSettings settings;
        try
        {
            settings = JsonSerializer.Deserialize<ProjectSettings>(File.ReadAllBytes(file), Format)
                ?? throw new InvalidDataException($"{FileName} is not a JSON object.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"{FileName}: {exception.Message}", exception);
        }

        return settings.Problem() is { } problem ? throw new InvalidDataException($"{FileName}: {problem}") : settings;
    }

    private string? Problem()
    {
        if (Platforms is not { Count: > 0 })
        {
            return "'platforms' is empty. List at least one, or remove it for the desktop ones.";
        }

        var unknown = Platforms.FirstOrDefault(name => !KnownPlatforms.Contains(name, StringComparer.Ordinal));
        if (unknown is not null)
        {
            return $"unknown platform '{unknown}'. Use {string.Join(", ", KnownPlatforms)}.";
        }

        if (AndroidApp is { MinimumVersion: < LowestAndroid })
        {
            return $"'androidApp.minimumVersion' cannot be below {LowestAndroid}.";
        }

        if (
            IosApp is { MinimumVersion: var ios }
            && (!Version.TryParse(ios, out var asked) || asked < Version.Parse(LowestIos))
        )
        {
            return $"'iosApp.minimumVersion' must be a version of at least {LowestIos}.";
        }

        return null;
    }
}

/// <summary>What a phone shows and identifies an app by.</summary>
/// <param name="Id">The reverse domain id, such as <c>com.example.mygame</c>.</param>
/// <param name="Name">The name under the icon.</param>
/// <param name="Version">The version players see.</param>
public sealed record AppSettings(string Id = "", string Name = "", string Version = "1.0");

/// <summary>Where a packaged app plays.</summary>
/// <param name="Host">The server's host name or address.</param>
/// <param name="Port">The game port.</param>
/// <param name="LoginPort">The TLS login port.</param>
/// <param name="LoginHost">The name on the server's certificate, when it is not <paramref name="Host"/>.</param>
/// <param name="Pin">The certificate fingerprint the server printed.</param>
/// <param name="CertificateAuthority">Whether the certificate comes from a public authority instead.</param>
/// <param name="Zone">The zone to enter.</param>
public sealed record ServerSettings(
    string Host = "",
    int Port = 7777,
    int LoginPort = 7778,
    string LoginHost = "",
    string Pin = "",
    bool CertificateAuthority = false,
    string Zone = "9f1c2a4e-7b3d-4c5a-8e6f-0a1b2c3d4e5f"
);

/// <summary>Android choices.</summary>
/// <param name="MinimumVersion">The lowest API level.</param>
public sealed record AndroidSettings(int MinimumVersion = ProjectSettings.LowestAndroid);

/// <summary>iOS choices.</summary>
/// <param name="MinimumVersion">The lowest iOS version.</param>
public sealed record IosSettings(string MinimumVersion = ProjectSettings.LowestIos);
