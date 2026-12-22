namespace CryBits.Editors.Services;

/// <summary>The project folders opened last, newest first, kept one per line in a small file.</summary>
internal static class RecentProjects
{
    private const int Limit = 8;

    internal static IReadOnlyList<string> Load(string? file)
    {
        try
        {
            return file is not null && File.Exists(file)
                ? [.. File.ReadAllLines(file).Where(static line => line.Length > 0).Take(Limit)]
                : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    internal static IReadOnlyList<string> Add(string? file, IEnumerable<string> current, string path)
    {
        string[] next = [path, .. current.Where(item => item != path).Take(Limit - 1)];
        if (file is not null)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
                File.WriteAllLines(file, next);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The list is a convenience; a read-only settings folder must not stop editing.
            }
        }

        return next;
    }
}
