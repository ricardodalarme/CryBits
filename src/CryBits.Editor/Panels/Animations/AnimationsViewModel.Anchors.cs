using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Editor.ViewModels;
using CryBits.Rendering.Animation;

namespace CryBits.Editor.Panels.Animations;

/// <summary>Where the hand and head are on each picture, for held weapons and hats.</summary>
public sealed partial class AnimationsViewModel
{
    /// <summary>The places a picture can have.</summary>
    public IReadOnlyList<string> PointChoices { get; } = ["Hand", "Head"];

    /// <summary>The place a click puts down.</summary>
    public string SelectedPoint
    {
        get;
        set
        {
            if (value is not null && SetProperty(ref field, value))
            {
                RaiseAnchorStates();
            }
        }
    } = "Hand";

    /// <summary>The picture of the chosen step, facing the chosen way.</summary>
    public AnimationFrame? StepPicture =>
        Clip() is { } clip && _step >= 0 && _step < clip.Directions[0].Count
            ? clip.Directions[Math.Min(_facing, clip.Directions.Count - 1)][_step]
            : null;

    /// <summary>The hand or head on that picture, as the game would use it.</summary>
    public (int X, int Y)? StepAnchor =>
        StepPicture is { } picture && Shown is { SpriteSheet: not null } asset
            ? SheetAnchors.On(asset, picture, Math.Min(_facing, (int)asset.SpriteSheet.Directions - 1), Point)
            : null;

    /// <summary>Whether that picture has the place set, not guessed from another.</summary>
    public bool HasOwnAnchor => StepPicture is { } picture && Shown?.SpriteSheet?.AnchorOn(picture, Point) is not null;

    /// <summary>What the point shows.</summary>
    public string AnchorHint =>
        HasOwnAnchor
            ? $"The {SelectedPoint.ToLowerInvariant()} is set on this picture."
            : $"Click where the {SelectedPoint.ToLowerInvariant()} is. Until then the point is a guess, or the one of the standing picture.";

    /// <summary>Takes the point off the chosen picture.</summary>
    public RelayCommand RemovePointCommand { get; private set; } = null!;

    /// <summary>Puts the point of the chosen picture on every step facing the same way.</summary>
    public RelayCommand CopyPointCommand { get; private set; } = null!;

    private AnchorPoint Point => SelectedPoint == "Head" ? AnchorPoint.Head : AnchorPoint.Hand;

    /// <summary>Puts the chosen place on the chosen picture.</summary>
    /// <param name="x">Pixels from the left of the picture.</param>
    /// <param name="y">Pixels from the top of the picture.</param>
    public void PlacePoint(int x, int y)
    {
        if (
            StepPicture is { } picture
            && x >= 0
            && y >= 0
            && x < picture.Width
            && y < picture.Height
            && Shown?.SpriteSheet?.AnchorOn(picture, Point) != (x, y)
        )
        {
            WriteAnchors([picture], (x, y), $"{SelectedPoint} set.");
        }
    }

    private void InitializeAnchors()
    {
        RemovePointCommand = new RelayCommand(
            () => WriteAnchors([StepPicture!.Value], null, $"{SelectedPoint} removed."),
            () => HasOwnAnchor
        );
        CopyPointCommand = new RelayCommand(
            () =>
            {
                var clip = Clip()!;
                WriteAnchors(
                    clip.Directions[Math.Min(_facing, clip.Directions.Count - 1)],
                    StepAnchor,
                    $"{SelectedPoint} set on every step facing this way."
                );
            },
            () => StepPicture is not null
        );
    }

    private void WriteAnchors(IReadOnlyList<AnimationFrame> pictures, (int X, int Y)? at, string said)
    {
        if (
            _session is null
            || SelectedSheet is not { } entry
            || !_assets.TryGet(entry.Id, out var asset)
            || Shown?.SpriteSheet is not { } sheet
        )
        {
            return;
        }

        // A sheet the game still reads by itself is written with its pictures, so they can be named.
        var anchors = sheet
            .Anchors.Where(anchor =>
                anchor.Point != Point
                || !pictures.Any(picture =>
                    (picture.X, picture.Y, picture.Mirrored) == (anchor.PictureX, anchor.PictureY, anchor.Mirrored)
                )
            )
            .Concat(
                at is { } place
                    ? pictures
                        .Select(picture => (picture.X, picture.Y, picture.Mirrored))
                        .Distinct()
                        .Select(picture => new SheetAnchor(
                            picture.X,
                            picture.Y,
                            picture.Mirrored,
                            Point,
                            place.X,
                            place.Y
                        ))
                    : []
            );
        Status = said;
        _session.Apply(
            new SetSheetAnimationsEdit(
                asset.Id,
                Shown.Frames,
                new SpriteSheetDefinition(sheet.Directions, sheet.Animations, [.. anchors]),
                Shown.PivotX,
                Shown.PivotY
            )
        );
        EditStaged?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseAnchorStates()
    {
        OnPropertyChanged(nameof(StepPicture));
        OnPropertyChanged(nameof(StepAnchor));
        OnPropertyChanged(nameof(HasOwnAnchor));
        OnPropertyChanged(nameof(AnchorHint));
        RemovePointCommand.RaiseCanExecuteChanged();
        CopyPointCommand.RaiseCanExecuteChanged();
    }
}
