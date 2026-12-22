namespace CryBits.Content.Pipeline.Workspace.Diffs;

/// <summary>
/// How a document changed between the base snapshot and a draft.
/// </summary>
/// <remarks>
/// The numeric values are part of the diff contract and must never be renumbered.
/// </remarks>
public enum ChangeKind : byte
{
    /// <summary>The document did not exist in the base snapshot.</summary>
    Added = 0,

    /// <summary>The document existed in both snapshots with different content.</summary>
    Modified = 1,

    /// <summary>The document existed in the base snapshot and was removed.</summary>
    Removed = 2,
}
