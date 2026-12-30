using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Rendering.Animation;

namespace CryBits.Editor.Panels.Animations;

/// <summary>Where the hand and the head are on the chosen picture.</summary>
public sealed class AnimationAnchorEditor : ViewModelBase
{
    private readonly AnimationsViewModel _owner;

    internal AnimationAnchorEditor(AnimationsViewModel owner)
    {
        _owner = owner;
        Rows = [new AnchorRow(this, AnchorPoint.Hand), new AnchorRow(this, AnchorPoint.Head)];
        RemovePointCommand = new RelayCommand(() => Remove(Point), () => HasOwnAnchor);
        CopyPointCommand = new RelayCommand(Copy, () => StepPicture is not null);
    }

    /// <summary>The places a picture can have.</summary>
    public IReadOnlyList<string> PointChoices { get; } = ["Hand", "Head"];

    /// <summary>The places with where they are on the chosen picture.</summary>
    public IReadOnlyList<AnchorRow> Rows { get; }

    /// <summary>The place a click puts down.</summary>
    public string SelectedPoint
    {
        get;
        set
        {
            if (value is not null && SetProperty(ref field, value))
            {
                Raise();
            }
        }
    } = "Hand";

    /// <summary>The row of <see cref="SelectedPoint"/>.</summary>
    public AnchorRow? SelectedRow
    {
        get => Rows.First(row => row.Name == SelectedPoint);
        set => SelectedPoint = value?.Name!;
    }

    /// <summary>The picture of the chosen step, facing the chosen way.</summary>
    public AnimationFrame? StepPicture => _owner.Timeline.Picture;

    /// <summary>The image file the picture is on.</summary>
    public string? ImagePath => _owner.Preview.ImagePath;

    /// <summary>The hand or head on that picture, as the game would use it.</summary>
    public (int X, int Y)? StepAnchor => On(Point);

    /// <summary>Whether that picture has the place set, not guessed from another.</summary>
    public bool HasOwnAnchor => HasOwn(Point);

    /// <summary>What the point shows.</summary>
    public string Hint =>
        HasOwnAnchor
            ? $"The {SelectedPoint.ToLowerInvariant()} is set on this picture."
            : $"Click where the {SelectedPoint.ToLowerInvariant()} is. Until then the point is a guess, or the one of the standing picture.";

    /// <summary>Takes the point off the chosen picture.</summary>
    public RelayCommand RemovePointCommand { get; }

    /// <summary>Puts the point of the chosen picture on every step facing the same way.</summary>
    public RelayCommand CopyPointCommand { get; }

    private AssetDescriptor? Shown => _owner.Preview.Shown;

    private AnchorPoint Point => SelectedPoint == "Head" ? AnchorPoint.Head : AnchorPoint.Hand;

    /// <summary>Puts the chosen place on the chosen picture.</summary>
    /// <param name="x">Pixels from the left of the picture.</param>
    /// <param name="y">Pixels from the top of the picture.</param>
    public void PlacePoint(int x, int y) => Place(Point, x, y);

    internal (int X, int Y)? On(AnchorPoint point) =>
        StepPicture is { } picture && Shown is { SpriteSheet: not null } asset
            ? SheetAnchors.On(
                asset,
                picture,
                Math.Min(_owner.Timeline.FacingIndex, (int)asset.SpriteSheet.Directions - 1),
                point
            )
            : null;

    internal bool HasOwn(AnchorPoint point) =>
        StepPicture is { } picture && Shown?.SpriteSheet?.AnchorOn(picture, point) is not null;

    internal void Place(AnchorPoint point, int x, int y)
    {
        if (
            StepPicture is { } picture
            && x >= 0
            && y >= 0
            && x < picture.Width
            && y < picture.Height
            && Shown?.SpriteSheet?.AnchorOn(picture, point) != (x, y)
        )
        {
            Write(point, [picture], (x, y), $"{point} set.");
        }
    }

    internal void Remove(AnchorPoint point) => Write(point, [StepPicture!.Value], null, $"{point} removed.");

    internal void Raise()
    {
        OnPropertyChanged(string.Empty);
        foreach (var row in Rows)
        {
            row.Raise();
        }

        RemovePointCommand.RaiseCanExecuteChanged();
        CopyPointCommand.RaiseCanExecuteChanged();
    }

    private void Copy()
    {
        var clip = _owner.ClipList.CurrentClip()!;
        Write(
            Point,
            clip.Directions[Math.Min(_owner.Timeline.FacingIndex, clip.Directions.Count - 1)],
            StepAnchor,
            $"{SelectedPoint} set on every step facing this way."
        );
    }

    private void Write(AnchorPoint point, IReadOnlyList<AnimationFrame> pictures, (int X, int Y)? at, string said)
    {
        if (_owner.EditedSheet() is null || Shown?.SpriteSheet is not { } sheet)
        {
            return;
        }

        // A sheet the game still reads by itself is written with its pictures, so they can be named.
        var anchors = sheet
            .Anchors.Where(anchor =>
                anchor.Point != point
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
                            point,
                            place.X,
                            place.Y
                        ))
                    : []
            );
        _owner.ApplyEdit(
            new SetSheetAnimationsEdit(
                Shown.Id,
                Shown.Frames,
                new SpriteSheetDefinition(sheet.Directions, sheet.Animations, [.. anchors]),
                Shown.PivotX,
                Shown.PivotY
            ),
            said
        );
    }
}
