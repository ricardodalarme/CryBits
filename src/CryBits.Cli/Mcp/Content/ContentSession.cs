using System.Collections.Concurrent;
using CryBits.Content.Definitions;
using CryBits.Content.Pipeline;
using CryBits.Content.Pipeline.Tools;
using CryBits.Contracts.Modules;
using CryBits.Gameplay.Shared.Registration;

namespace CryBits.Cli.Mcp.Content;

/// <summary>
/// Per-project content sessions keyed by the real project root, with one lock per project.
/// </summary>
/// <remarks>
/// Two agents editing different projects run concurrently because each root has its own gate. Calls
/// on the same project serialize so two tools never interleave edits, validation, and folder saves.
/// Keys resolve symbolic links and compare case-insensitively on the operating systems whose file
/// system usually ignores case, so a project reached through two paths still shares one session.
/// </remarks>
public sealed class ContentSession
{
    private readonly ConcurrentDictionary<string, ProjectEntry> _projects = new(PathComparer);

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

    /// <summary>Opens an existing project on first use and runs one action under its lock.</summary>
    /// <typeparam name="T">The action result.</typeparam>
    /// <param name="path">The project folder path.</param>
    /// <param name="action">The action to run while holding the project lock.</param>
    /// <param name="cancellationToken">Cancels waiting for the lock or opening the project.</param>
    /// <returns>The action result.</returns>
    public async Task<T> WithProjectAsync<T>(
        string path,
        Func<ContentProject, T> action,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(action);
        var (key, entry) = Entry(path);
        await entry.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            entry.Project ??= ContentProject.Open(key, LoadModules(key));
            return RunLocked(entry, action);
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    /// <summary>Runs one action only when the project is already open in this server.</summary>
    /// <typeparam name="T">The action result.</typeparam>
    /// <param name="path">The project folder path.</param>
    /// <param name="action">The action to run while holding the project lock.</param>
    /// <param name="cancellationToken">Cancels waiting for the lock.</param>
    /// <returns>The action result.</returns>
    /// <exception cref="ContentToolException">The project is not open in this server.</exception>
    public async Task<T> WithOpenProjectAsync<T>(
        string path,
        Func<ContentProject, T> action,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(action);
        var (key, entry) = Entry(path);
        await entry.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (entry.Project is null)
            {
                throw NotOpen(key);
            }

            return RunLocked(entry, action);
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    /// <summary>Creates a project on first use and runs one action under its lock.</summary>
    /// <typeparam name="T">The action result.</typeparam>
    /// <param name="path">The new project folder path.</param>
    /// <param name="template">The template to write.</param>
    /// <param name="action">The action to run while holding the project lock.</param>
    /// <param name="cancellationToken">Cancels waiting for the lock or creating the project.</param>
    /// <returns>The action result.</returns>
    public async Task<T> CreateProjectAsync<T>(
        string path,
        ContentProjectTemplate template,
        Func<ContentProject, T> action,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(action);
        var (key, entry) = Entry(path);
        await entry.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (entry.Project is not null)
            {
                throw new ContentToolException(
                    "content.project.open",
                    FormattableString.Invariant($"The project at '{key}' is already open in this server.")
                );
            }

            var project = ContentProject.Create(key, template);
            entry.Project = project;
            return RunLocked(entry, action);
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    /// <summary>
    /// The content the project's <c>modules/*.dll</c> register. The assemblies run with full trust, so none
    /// that a link leads outside the project is loaded.
    /// </summary>
    private static ContentModules LoadModules(string root)
    {
        var folder = ContentPaths.ResolveInsideProject(root, ModuleFolder.Name);
        if (!Directory.Exists(folder))
        {
            return new ContentModules(new GameBuilder().Add<RpgShared>().Build().Effects, []);
        }

        foreach (var file in Directory.EnumerateFiles(folder, "*.dll"))
        {
            ContentPaths.ResolveInsideProject(
                root,
                FormattableString.Invariant($"{ModuleFolder.Name}/{Path.GetFileName(file)}")
            );
        }

        try
        {
            return ModuleFolder.LoadContent(root, new RpgShared());
        }
        catch (ModuleException exception)
        {
            throw new ContentToolException("content.modules.invalid", exception.Message, exception);
        }
    }

    private static T RunLocked<T>(ProjectEntry entry, Func<ContentProject, T> action)
    {
        try
        {
            return action(entry.Project!);
        }
        catch (ContentToolException exception)
            when (string.Equals(exception.Code, "project.changed", StringComparison.Ordinal))
        {
            // The folder changed under the session, so the next call reopens it from disk.
            entry.Project = null;
            throw;
        }
    }

    private static ContentToolException NotOpen(string key) =>
        new(
            "content.project.not-open",
            FormattableString.Invariant($"The project at '{key}' is not open in this server. Call open_project first.")
        );

    private (string Key, ProjectEntry Entry) Entry(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string key;
        try
        {
            var full = Path.GetFullPath(path);
            key = Path.TrimEndingDirectorySeparator(ContentPaths.ResolveRealPath(full));
        }
        catch (Exception exception)
            when (exception
                    is ArgumentException
                        or NotSupportedException
                        or PathTooLongException
                        or IOException
                        or UnauthorizedAccessException
            )
        {
            throw new ContentToolException(
                "content.project.path-invalid",
                FormattableString.Invariant($"'{path}' is not a valid project folder path."),
                exception
            );
        }

        return (key, _projects.GetOrAdd(key, static _ => new ProjectEntry()));
    }

    private sealed class ProjectEntry
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);

        public ContentProject? Project { get; set; }
    }
}
