using CryBits.Content.Pipeline.Workspace.Documents;
using System.Collections.Immutable;

namespace CryBits.Content.Pipeline.Workspace.Diffs;

/// <summary>
/// The granularity of a merge conflict.
/// </summary>
/// <remarks>
/// Map metadata and every other non-chunk document conflict as a whole document; map chunks conflict
/// independently so one contested chunk does not block the rest of the map.
/// </remarks>
public enum WorkspaceConflictKind : byte
{
    /// <summary>The whole document changed differently on both sides.</summary>
    Document = 0,

    /// <summary>One map chunk changed differently on both sides.</summary>
    Chunk = 1,
}

/// <summary>
/// One document that local and remote changed in different ways.
/// </summary>
/// <param name="Path">The contested document.</param>
/// <param name="Kind">The granularity of the conflict.</param>
public readonly record struct WorkspaceConflict(DocumentPath Path, WorkspaceConflictKind Kind);

/// <summary>
/// Why a three-way merge did not produce a snapshot.
/// </summary>
/// <remarks>
/// The numeric values are part of the merge contract and must never be renumbered.
/// </remarks>
public enum WorkspaceMergeFailure : byte
{
    /// <summary>The merge succeeded.</summary>
    None = 0,

    /// <summary>The local snapshot was not derived from the supplied merge base.</summary>
    StaleBase = 1,

    /// <summary>The three snapshots do not share one content schema version.</summary>
    SchemaMismatch = 2,

    /// <summary>Local and remote changed the same document differently.</summary>
    Conflicts = 3,
}

/// <summary>
/// The outcome of one <see cref="WorkspaceMerge"/> attempt.
/// </summary>
/// <remarks>
/// A failed merge never guesses: the conflicting documents keep the ancestor value in the working set,
/// no merged snapshot is returned, and the caller must resolve the listed conflicts before retrying.
/// </remarks>
/// <param name="Failure">The reason the merge failed, or <see cref="WorkspaceMergeFailure.None"/>.</param>
/// <param name="Conflicts">The contested documents in stable path order.</param>
public sealed record WorkspaceMergeReport(
    WorkspaceMergeFailure Failure,
    ImmutableArray<WorkspaceConflict> Conflicts)
{
    /// <summary>A report for a successful merge.</summary>
    public static WorkspaceMergeReport Clean { get; } = new(WorkspaceMergeFailure.None, []);

    /// <summary>Returns <see langword="true"/> when the merge produced a snapshot.</summary>
    public bool Succeeded => Failure == WorkspaceMergeFailure.None;

    /// <summary>Returns <see langword="true"/> when the merge base is stale.</summary>
    public bool IsStaleBase => Failure == WorkspaceMergeFailure.StaleBase;

    /// <summary>Returns <see langword="true"/> when the schema versions disagree.</summary>
    public bool IsSchemaMismatch => Failure == WorkspaceMergeFailure.SchemaMismatch;

    /// <summary>Returns <see langword="true"/> when at least one document conflicts.</summary>
    public bool HasConflicts => Failure == WorkspaceMergeFailure.Conflicts;
}
