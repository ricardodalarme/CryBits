using System.Text.Json;
using CryBits.Client.Connection;
using CryBits.Client.Login;
using CryBits.Client.Session;

namespace CryBits.Client.Startup;

/// <summary>A game that comes inside an app: its content and the server it was made for.</summary>
public static class PackagedGame
{
    /// <summary>The file beside the content bundle that says where to play.</summary>
    public const string ConnectionFileName = "client.json";

    /// <summary>Prepares a session for a packaged game. Nothing connects yet.</summary>
    /// <param name="gameFolder">A writable folder holding the bundle and <see cref="ConnectionFileName"/>.</param>
    /// <returns>The client.</returns>
    /// <exception cref="InvalidDataException">The package has no usable connection file.</exception>
    public static ClientGraph Open(string gameFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameFolder);
        var connection = ReadConnection(File.ReadAllBytes(Path.Combine(gameFolder, ConnectionFileName)));
        return ClientGraph.Create(
            new ClientCompositionOptions
            {
                Connection = connection with { PinStorePath = Path.Combine(gameFolder, "trusted-servers.txt") },
            },
            gameFolder
        );
    }

    /// <summary>Reads a connection file.</summary>
    /// <param name="json">The bytes of <see cref="ConnectionFileName"/>.</param>
    /// <returns>The connection it describes.</returns>
    /// <exception cref="InvalidDataException">A value is missing or malformed.</exception>
    public static ClientConnectionOptions ReadConnection(ReadOnlyMemory<byte> json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            return new ClientConnectionOptions
            {
                Host = root.GetProperty("host").GetString()!,
                Port = root.GetProperty("port").GetInt32(),
                LoginPort = root.GetProperty("loginPort").GetInt32(),
                LoginHost = root.GetProperty("loginHost").GetString()!,
                Pin = root.GetProperty("pin").GetString()!,
                TrustMode = root.GetProperty("certificateAuthority").GetBoolean() ? LoginTrustMode.Ca : null,
                ZoneId = root.GetProperty("zone").GetGuid(),
            };
        }
        catch (Exception exception)
            when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException($"{ConnectionFileName} is not usable: {exception.Message}", exception);
        }
    }
}
