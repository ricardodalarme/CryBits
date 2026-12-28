using CryBits.Content.Catalogs;
using CryBits.Content.Definitions;
using CryBits.Content.Maps;
using CryBits.Content.Pipeline;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Session;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Contracts.Modules;
using CryBits.Core.Diagnostics;
using CryBits.Core.Ids;
using CryBits.Core.Math;
using CryBits.Gameplay.Shared.Registration;

namespace CryBits.Editor.Services.Play;

/// <summary>One request to compile the open project into a game folder for Play.</summary>
/// <param name="ProjectFolder">The saved project folder to compile.</param>
/// <param name="SessionFolder">A temporary folder that holds the game and setup files.</param>
/// <param name="StartMap">The map the test character should enter, or <see langword="null"/>.</param>
/// <param name="StartMapName">A readable name for the start map in the log, or <see langword="null"/>.</param>
public sealed record PlayBuildRequest(
    string ProjectFolder,
    string SessionFolder,
    MapId? StartMap = null,
    string? StartMapName = null
);

/// <summary>The outcome of compiling a game folder for Play.</summary>
/// <param name="Success">Whether the game bundle was written.</param>
/// <param name="GameFolder">The folder that holds <c>content.cbz</c>.</param>
/// <param name="Problems">The compiler problems, or a human-readable reason for a failure.</param>
public sealed record PlayBuildResult(bool Success, string GameFolder, IReadOnlyList<string> Problems);

/// <summary>Compiles the open project into a game folder the server and client can load.</summary>
public interface IPlayGameBuilder
{
    /// <summary>Compiles one game folder.</summary>
    /// <param name="request">What to compile and where.</param>
    /// <param name="ct">Cancels the compile.</param>
    /// <returns>The outcome.</returns>
    Task<PlayBuildResult> BuildAsync(PlayBuildRequest request, CancellationToken ct = default);
}

/// <summary>
/// Builds a playable game folder from the saved project.
/// </summary>
/// <remarks>
/// When a start map is supplied, the build copies the authoring files into the temporary session folder and
/// moves the test character's class start to that map before compiling. The open project on disk is never
/// changed. The copy is what lets one click enter the map the author is editing even though a new character
/// normally starts at its class start map.
/// </remarks>
public sealed class EditorPlayGameBuilder : IPlayGameBuilder
{
    /// <inheritdoc />
    public Task<PlayBuildResult> BuildAsync(PlayBuildRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => BuildAsyncCore(request, ct), ct);
    }

    private static async Task<PlayBuildResult> BuildAsyncCore(PlayBuildRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var gameFolder = Path.Combine(request.SessionFolder, "game");
        Directory.CreateDirectory(gameFolder);
        var authoringRoot = request.ProjectFolder;

        if (request.StartMap is { IsEmpty: false } startMap)
        {
            (var prepared, var preparedRoot, var problem) = await TryPrepareStartMapAsync(request, startMap, ct)
                .ConfigureAwait(false);
            if (!prepared)
            {
                return new PlayBuildResult(false, gameFolder, [problem!]);
            }

            authoringRoot = preparedRoot!;
        }

        ct.ThrowIfCancellationRequested();
        ContentVocabulary effects;
        IReadOnlyList<Type> definitionTypes;
        try
        {
            effects = ModuleFolder.LoadEffects(request.ProjectFolder, new RpgShared());
            definitionTypes = ModuleFolder.LoadDefinitionTypes(request.ProjectFolder, new RpgShared());
        }
        catch (ModuleException exception)
        {
            return new PlayBuildResult(false, gameFolder, [exception.Message]);
        }

        var result = ContentCompiler.Compile(
            new ContentCompileRequest(
                authoringRoot,
                Path.Combine(authoringRoot, "assets"),
                ContentRevision.New(),
                ContentSchemaVersion.Current,
                Strict: true,
                Path.Combine(gameFolder, "content.cbz"),
                effects,
                ModuleDefinitionTypes: definitionTypes
            )
        );
        if (!result.Success)
        {
            string[] problems = [.. result.Diagnostics.Select(Describe)];
            return new PlayBuildResult(
                false,
                gameFolder,
                problems.Length == 0 ? ["The game did not compile."] : problems
            );
        }

        CopyModules(request.ProjectFolder, gameFolder);
        return new PlayBuildResult(true, gameFolder, []);
    }

    private static async Task<(bool Prepared, string? Root, string? Problem)> TryPrepareStartMapAsync(
        PlayBuildRequest request,
        MapId startMap,
        CancellationToken ct
    )
    {
        var preparedRoot = Path.Combine(request.SessionFolder, "authoring");
        try
        {
            CopyDirectory(request.ProjectFolder, preparedRoot);
            var folder = EditorProjects.Open(
                preparedRoot,
                ModuleFolder.LoadEffects(request.ProjectFolder, new RpgShared())
            );
            if (!folder.Snapshot.Maps.TryGet(startMap, out var map))
            {
                var missing = FormattableString.Invariant(
                    $"The map '{request.StartMapName ?? startMap.Value.ToString("D")}' is not in the saved project."
                );
                return (false, null, missing);
            }

            var store = new ProjectFolderStore(folder);
            using var session = new ProjectSession(folder.Snapshot, store, folder.Effects);
            (var position, var facing) = ChooseStart(map);
            foreach (var definition in folder.Snapshot.Definitions.Classes.All)
            {
                session.Apply(
                    new UpdateDefinitionEdit<ClassDefinition>(
                        definition.Id,
                        definition with
                        {
                            StartMap = startMap,
                            StartPosition = position,
                            StartDirection = facing,
                        }
                    )
                );
            }

            var saved = await session.SaveAsync(ct).ConfigureAwait(false);
            if (saved.Outcome is not (SaveOutcome.Saved or SaveOutcome.NothingToSave))
            {
                return (false, null, saved.Message);
            }

            return (true, preparedRoot, null);
        }
        catch (Exception exception)
            when (exception
                    is ProjectFolderException
                        or IOException
                        or UnauthorizedAccessException
                        or ArgumentException
                        or ModuleException
            )
        {
            return (false, null, exception.Message);
        }
    }

    /// <summary>Gives the Play game the project's module assemblies.</summary>
    private static void CopyModules(string projectFolder, string gameFolder)
    {
        var modules = Path.Combine(projectFolder, ModuleFolder.Name);
        if (!Directory.Exists(modules) || Directory.GetFiles(modules, "*.dll") is not { Length: > 0 } assemblies)
        {
            return;
        }

        var target = Directory.CreateDirectory(Path.Combine(gameFolder, ModuleFolder.Name)).FullName;
        foreach (var file in assemblies)
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        }
    }

    private static (TilePosition Position, Direction Facing) ChooseStart(MapContent map)
    {
        foreach (var spawn in map.Definition.Spawns)
        {
            if (spawn.Kind == SpawnKind.Player)
            {
                return (spawn.Position, spawn.Facing);
            }
        }

        var bounds = map.Definition.Bounds;
        if (bounds.IsEmpty)
        {
            return (TilePosition.Zero, Direction.Down);
        }

        var preferred = new TilePosition(bounds.X + (bounds.Width / 2), bounds.Y + (bounds.Height / 2));
        var radius = Math.Max(bounds.Width, bounds.Height);
        for (var distance = 0; distance <= radius; distance++)
        {
            for (var y = preferred.Y - distance; y <= preferred.Y + distance; y++)
            {
                for (var x = preferred.X - distance; x <= preferred.X + distance; x++)
                {
                    var candidate = new TilePosition(x, y);
                    if (
                        Math.Max(Math.Abs(x - preferred.X), Math.Abs(y - preferred.Y)) == distance
                        && bounds.Contains(candidate)
                        && !IsBlocked(map, candidate)
                    )
                    {
                        return (candidate, Direction.Down);
                    }
                }
            }
        }

        return (preferred, Direction.Down);
    }

    private static bool IsBlocked(MapContent map, TilePosition position)
    {
        if (!map.TryGetChunk(ChunkCoord.FromTile(position), out var chunk))
        {
            return false;
        }

        var localX = TileGeometry.LocalX(position);
        var localY = TileGeometry.LocalY(position);
        if (chunk.Collision.IsBlocked(localX, localY))
        {
            return true;
        }

        return chunk.TryGetAttribute(TileGeometry.LocalIndex(localX, localY), out var attribute) && attribute.Blocked;
    }

    private static string Describe(Diagnostic diagnostic) =>
        string.IsNullOrWhiteSpace(diagnostic.Source)
            ? diagnostic.Message
            : FormattableString.Invariant($"{diagnostic.Source}: {diagnostic.Message}");

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, directory)));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            // A running single-player server holds its lock file open.
            if (!file.EndsWith(".server-lock", StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(file, Path.Combine(target, Path.GetRelativePath(source, file)), overwrite: true);
            }
        }
    }
}
