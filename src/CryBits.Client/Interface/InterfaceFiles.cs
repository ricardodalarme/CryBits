using System.Collections.Immutable;
using CryBits.Content.Reading;
using CryBits.Core.Ids;
using ToolsUtilities;

namespace CryBits.Client.Interface;

/// <summary>
/// The Gum interface project and its files, either from the compiled bundle or the client's default folder.
/// </summary>
/// <remarks>
/// The bundle carries the Gum project, its images and fonts as bytes. Gum reads them through its file hook, so
/// the client never needs loose files beside the compiled game (ADR-077), and a game's edited interface travels
/// with the content revision that the server and client share.
/// </remarks>
public sealed class InterfaceFiles
{
    private readonly IReadOnlyDictionary<string, byte[]>? _memory;
    private readonly string? _diskRoot;
    private readonly string? _virtualRoot;

    private InterfaceFiles(
        IReadOnlyDictionary<string, byte[]>? memory,
        string? diskRoot,
        string? virtualRoot,
        string projectPath
    )
    {
        _memory = memory;
        _diskRoot = diskRoot;
        _virtualRoot = virtualRoot;
        ProjectPath = projectPath;
    }

    /// <summary>The path of the project file passed to Gum.</summary>
    public string ProjectPath { get; }

    /// <summary>Whether the project lives in the compiled bundle rather than a folder on disk.</summary>
    public bool IsBundled => _memory is not null;

    /// <summary>Builds the project view from the bundle's interface files.</summary>
    /// <param name="files">The files decoded from the bundle.</param>
    /// <param name="revision">The content revision, which names the virtual root.</param>
    /// <param name="projectFile">The project file the client loads.</param>
    /// <returns>The interface files.</returns>
    /// <exception cref="InvalidDataException">The bundle has no project file.</exception>
    public static InterfaceFiles FromBundle(
        ImmutableArray<ContentUiFile> files,
        ContentRevision revision,
        string projectFile = "Game.gumj"
    )
    {
        var memory = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            memory[file.Path] = file.Payload.ToArray();
        }

        if (!memory.ContainsKey(projectFile))
        {
            throw new InvalidDataException(
                $"The compiled interface has no {projectFile}. Rebuild the game with the ui folder."
            );
        }

        var root = Path.Combine(Path.GetTempPath(), "crybits-interface", revision.Value.ToString("N"))
            .Replace('\\', '/');
        return new InterfaceFiles(memory, diskRoot: null, root, root + "/" + projectFile);
    }

    /// <summary>Builds the project view from a folder of Gum files.</summary>
    /// <param name="folder">The folder that holds the Gum project.</param>
    /// <param name="projectFile">The project file the client loads.</param>
    /// <returns>The interface files.</returns>
    /// <exception cref="InvalidDataException">The folder has no project file.</exception>
    public static InterfaceFiles FromFolder(string folder, string projectFile = "Game.gumj")
    {
        var root = Path.GetFullPath(folder);
        var projectPath = Path.Combine(root, projectFile);
        if (!File.Exists(projectPath))
        {
            throw new InvalidDataException($"The interface project was not found: {projectPath}");
        }

        return new InterfaceFiles(memory: null, root, virtualRoot: null, projectPath);
    }

    /// <summary>Lists the relative paths of every file in the project.</summary>
    /// <returns>The paths with forward slashes, in ordinal order.</returns>
    public IReadOnlyList<string> Paths()
    {
        if (_memory is not null)
        {
            return [.. _memory.Keys.OrderBy(static path => path, StringComparer.Ordinal)];
        }

        return
        [
            .. Directory
                .GetFiles(_diskRoot!, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(_diskRoot!, path).Replace('\\', '/'))
                .OrderBy(static path => path, StringComparer.Ordinal),
        ];
    }

    /// <summary>Reads one file of the project.</summary>
    /// <param name="relativePath">The project-relative path with forward slashes.</param>
    /// <param name="bytes">The file bytes.</param>
    /// <returns>Whether the file exists.</returns>
    public bool TryRead(string relativePath, out byte[] bytes)
    {
        var path = relativePath.Replace('\\', '/');
        if (_memory is not null)
        {
            if (_memory.TryGetValue(path, out var found))
            {
                bytes = found;
                return true;
            }

            bytes = [];
            return false;
        }

        var full = Path.Combine(_diskRoot!, path.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(full))
        {
            bytes = [];
            return false;
        }

        bytes = File.ReadAllBytes(full);
        return true;
    }

    /// <summary>Points Gum's file reader at the project, in memory when it came from a bundle.</summary>
    public void Mount()
    {
        if (_memory is null)
        {
            FileManager.CustomGetStreamFromFile = null;
            return;
        }

        var prefix = _virtualRoot + "/";
        var memory = _memory;
        FileManager.CustomGetStreamFromFile = path =>
        {
            var normalized = path.Replace('\\', '/');
            // On a phone Gum takes a rooted path for a relative one and puts "./Content" before it.
            var tail = prefix.TrimStart('/');
            var at = normalized.IndexOf(tail, StringComparison.OrdinalIgnoreCase);
            var key = at >= 0 ? normalized[(at + tail.Length)..] : normalized;
            if (!memory.TryGetValue(key, out var bytes))
            {
                throw new FileNotFoundException($"The interface file is not in the bundle: {key}", key);
            }

            return new MemoryStream(bytes, writable: false);
        };
    }
}
