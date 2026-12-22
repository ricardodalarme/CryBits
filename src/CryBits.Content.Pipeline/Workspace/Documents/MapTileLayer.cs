namespace CryBits.Content.Pipeline.Workspace.Documents;

/// <summary>
/// The tile layer of a chunk that a workspace edit addresses.
/// </summary>
/// <remarks>
/// The runtime model stores the ground and fringe layers as separate <c>TileLayer</c> instances. An
/// edit needs a discriminator to select one, so the workspace uses this slot enumeration rather than
/// exposing the layer objects themselves.
/// </remarks>
public enum MapTileLayer : byte
{
    /// <summary>The ground layer.</summary>
    Ground = 0,

    /// <summary>The fringe layer drawn above the ground layer.</summary>
    Fringe = 1,
}
