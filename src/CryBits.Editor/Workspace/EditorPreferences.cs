using System.Text.Json;

namespace CryBits.Editor.Workspace;

/// <summary>What the editor remembers about its user, kept in a small file outside any game folder.</summary>
internal sealed record EditorPreferences
{
    /// <summary>Whether the light theme is used; dark is the default.</summary>
    public bool LightTheme { get; init; }

    /// <summary>Whether starting the editor opens the project opened last; off by default.</summary>
    public bool OpenLastProject { get; init; }

    internal static EditorPreferences Load(string? file)
    {
        try
        {
            return file is not null && File.Exists(file)
                ? JsonSerializer.Deserialize<EditorPreferences>(File.ReadAllText(file)) ?? new()
                : new();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    internal void Save(string? file)
    {
        if (file is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(this));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A preference is a convenience; a read-only settings folder must not stop editing.
        }
    }
}
