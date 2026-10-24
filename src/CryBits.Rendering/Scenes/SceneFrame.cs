using CryBits.Core.Ids;
using CryBits.Rendering.Camera;
using CryBits.Rendering.DrawLists;

namespace CryBits.Rendering.Scenes;

/// <summary>
/// One composed frame: the ordered draw list plus the camera and revision it was built for.
/// </summary>
/// <remarks>
/// The frame is immutable. A host can hand it to a backend, keep it for a golden test, or compare it
/// against the next frame without risking that a later mutation changes what it describes.
/// </remarks>
/// <param name="DrawList">The ordered draw commands.</param>
/// <param name="Camera">The camera the commands were culled and transformed for.</param>
/// <param name="Revision">The content revision the map data came from.</param>
/// <param name="VisibleChunkCount">How many map chunks contributed static geometry.</param>
public sealed record SceneFrame(
    DrawList DrawList,
    CameraView Camera,
    ContentRevision Revision,
    int VisibleChunkCount)
{
    /// <summary>The number of commands in the frame.</summary>
    public int CommandCount => DrawList.Count;
}
