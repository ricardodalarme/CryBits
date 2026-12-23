using System.Security.Cryptography;
using System.Text.Json;
using CryBits.Content.Catalogs;
using CryBits.Server.Composition;
using CryBits.Server.Recording;

namespace CryBits.Cli.Replay;

/// <summary>A run that can be played again, with what has to be true when it ends.</summary>
public sealed record Recording
{
    /// <summary>The game project folder, from the checkout.</summary>
    public required string Game { get; init; }

    /// <summary>The world seed.</summary>
    public required ulong Seed { get; init; }

    /// <summary>The revision the game was compiled as.</summary>
    public required Guid Revision { get; init; }

    /// <summary>The SHA-256 of the compiled game, which tells a content change from an engine change.</summary>
    public required string Content { get; init; }

    /// <summary>What the simulation received and the hashes it reached, in tick order.</summary>
    public required IReadOnlyList<RecordingEvent> Events { get; init; }

    /// <summary>
    /// What must hold when the run ends, each <c>Name has text</c> or <c>Name lacks text</c>, matched against
    /// what that player observes.
    /// </summary>
    public IReadOnlyList<string> Checks { get; init; } = [];

    private static readonly JsonSerializerOptions Layout = new(RecordingEvent.Json) { WriteIndented = true };

    /// <summary>Reads the lines a development server wrote.</summary>
    /// <param name="path">The server's record file.</param>
    public static IReadOnlyList<RecordingEvent> ReadLog(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);
        var events = new List<RecordingEvent>();
        while (reader.ReadLine() is { } line)
        {
            // A server that was killed, or is still writing, can leave half a line at the end.
            if (!line.EndsWith('}'))
            {
                break;
            }

            events.Add(JsonSerializer.Deserialize<RecordingEvent>(line, RecordingEvent.Json)!);
        }

        return events;
    }

    /// <summary>The hash of a compiled game folder's content.</summary>
    /// <param name="folder">The compiled game.</param>
    public static string HashContent(string folder) =>
        Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, GameContent.BundleName))));

    /// <summary>Writes the recording to a file.</summary>
    /// <param name="path">The file.</param>
    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Layout) + "\n");
    }

    /// <summary>Reads a saved recording.</summary>
    /// <param name="path">The file.</param>
    public static Recording Load(string path) =>
        JsonSerializer.Deserialize<Recording>(File.ReadAllText(path), Layout)
        ?? throw new InvalidDataException($"{path} is not a recording.");
}
