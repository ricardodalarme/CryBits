using System.Globalization;

namespace CryBits.Editor.Workspace;

/// <summary>A project folder opened before.</summary>
/// <param name="Path">The folder.</param>
/// <param name="Opened">When it was last opened, in local time.</param>
internal sealed record RecentProject(string Path, DateTime Opened);

/// <summary>The project folders opened last, newest first, kept one per line in a small file.</summary>
internal static class RecentProjects
{
    private const int Limit = 20;

    internal static IReadOnlyList<RecentProject> Load(string? file)
    {
        try
        {
            return file is not null && File.Exists(file)
                ? [.. File.ReadAllLines(file).Select(Parse).OfType<RecentProject>().Take(Limit)]
                : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    internal static IReadOnlyList<RecentProject> Add(
        string? file,
        IReadOnlyList<RecentProject> current,
        string path,
        DateTime opened
    ) => Save(file, [new(path, opened), .. current.Where(item => item.Path != path).Take(Limit - 1)]);

    internal static IReadOnlyList<RecentProject> Remove(
        string? file,
        IReadOnlyList<RecentProject> current,
        string path
    ) => Save(file, [.. current.Where(item => item.Path != path)]);

    private static IReadOnlyList<RecentProject> Save(string? file, IReadOnlyList<RecentProject> projects)
    {
        if (file is not null)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllLines(
                    file,
                    projects.Select(static item =>
                        $"{item.Opened.ToString("o", CultureInfo.InvariantCulture)}\t{item.Path}"
                    )
                );
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The list is a convenience; a read-only settings folder must not stop editing.
            }
        }

        return projects;
    }

    private static RecentProject? Parse(string line) =>
        line.Split('\t', 2) is [var opened, { Length: > 0 } path]
        && DateTime.TryParse(opened, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var when)
            ? new(path, when)
            : null;
}
