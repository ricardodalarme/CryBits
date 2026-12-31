using CryBits.Core.Ids;

namespace CryBits.Editor.Play;

/// <summary>One request to play the open project.</summary>
/// <param name="ProjectFolder">The folder of the open project.</param>
/// <param name="SaveAsync">Saves the open project and returns <see langword="true"/> when it is safe to build.</param>
/// <param name="StartMap">The map the author is editing, or <see langword="null"/>.</param>
/// <param name="StartMapName">A readable name for the start map in the log, or <see langword="null"/>.</param>
public sealed record EditorPlayRequest(
    string ProjectFolder,
    Func<CancellationToken, Task<bool>> SaveAsync,
    MapId? StartMap = null,
    string? StartMapName = null
);
