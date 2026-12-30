using CryBits.Content.Assets;
using CryBits.Content.Catalogs;
using CryBits.Content.Pipeline.Folders;
using CryBits.Core.Ids;
using CryBits.Editor.Ui.Controls;

namespace CryBits.Editor.Panels.Definitions;

/// <summary>
/// The picture of an entry drawn from a character sheet: one frame, the character standing and facing down,
/// not the whole sheet.
/// </summary>
public static class CharacterPicture
{
    /// <summary>The picture to show for an asset: its file, cropped to one frame for a character sheet.</summary>
    public static string? Of(ContentSnapshot? content, AssetId id, string? file)
    {
        if (file is null || content?.Assets.Items.FirstOrDefault(asset => asset.Id == id) is not { } asset)
        {
            return file;
        }

        return Standing(asset) is { } frame ? PictureCrop.Of(file, frame.X, frame.Y, frame.Width, frame.Height) : file;
    }

    /// <summary>The frame shown, or <see langword="null"/> for a picture that is not a character sheet.</summary>
    public static AnimationFrame? Standing(AssetDescriptor asset)
    {
        if (asset.Kind != AssetKind.SpriteSheet)
        {
            return null;
        }

        var (sheet, frames) = (asset.SpriteSheet, asset.Frames);
        if (sheet is null)
        {
            // An uncut sheet is played as a 3 by 4 walking sheet.
            try
            {
                var cut = SheetPatterns.Build(
                    SheetPatterns.Cut(asset.Width, asset.Height, new SheetCutOptions(SheetPatternKind.Walk3x4))
                );
                (sheet, frames) = (cut.Sheet, cut.Frames);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        if (!sheet.TryGetAnimation(SpriteSheetDefinition.IdleAnimationName, out var idle))
        {
            return null;
        }

        var down = sheet.Directions switch
        {
            SpriteSheetDirections.Four => 2,
            SpriteSheetDirections.Eight => 4,
            _ => 0,
        };
        var index = idle!.FrameIndices[down * idle.FramesPerDirection(sheet.Directions)];
        return index < frames.Length ? frames[index] : null;
    }
}
