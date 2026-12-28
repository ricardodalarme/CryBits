using System.Collections.Immutable;
using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Workspace.Documents;
using CryBits.Core.Ids;

namespace CryBits.Content.Pipeline.Workspace.Editing;

/// <summary>Replaces the pictures, animations and pivot of a character sheet. The file is untouched.</summary>
/// <param name="Asset">The sheet.</param>
/// <param name="Frames">The pictures cut from the sheet.</param>
/// <param name="Sheet">The named animations over those pictures.</param>
/// <param name="PivotX">The pixel of a picture, from its left, that stands on the character's position.</param>
/// <param name="PivotY">The pixel of a picture, from its top, that stands on the character's position.</param>
public sealed record SetSheetAnimationsEdit(
    AssetId Asset,
    ImmutableArray<AnimationFrame> Frames,
    SpriteSheetDefinition Sheet,
    int PivotX,
    int PivotY
) : WorkspaceEdit
{
    /// <inheritdoc />
    public override DocumentPath Path => DocumentPath.Asset(Asset);

    internal override void Validate()
    {
        ArgumentNullException.ThrowIfNull(Sheet);
        ArgumentOutOfRangeException.ThrowIfNegative(PivotX);
        ArgumentOutOfRangeException.ThrowIfNegative(PivotY);
        Sheet.ValidateFrames(Frames.Length);
    }

    // A sheet removed from the game since the edit was made stays removed.
    internal override object? ApplyTo(IWorkspaceEditContext context, object? current) =>
        current is AssetDescriptor asset
            ? new AssetDescriptor(
                asset.Id,
                asset.Kind,
                asset.ContentHash,
                asset.Width,
                asset.Height,
                PivotX,
                PivotY,
                asset.AtlasPage,
                Frames,
                Sheet
            )
            : null;
}
