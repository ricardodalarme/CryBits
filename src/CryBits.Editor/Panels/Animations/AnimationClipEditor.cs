using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Folders;
using CryBits.Content.Pipeline.Workspace.Editing;
using CryBits.Core.Time;
using CryBits.Editor.Panels.Shell;
using CryBits.Rendering.Animation;

namespace CryBits.Editor.Panels.Animations;

/// <summary>One step of an animation as the chosen direction shows it.</summary>
/// <param name="Number">The place in the animation, from 1.</param>
/// <param name="Picture">The picture, or <see langword="null"/> when the image cannot be read.</param>
/// <param name="Milliseconds">How long it stays.</param>
/// <param name="Mirrored">Whether the picture is flipped.</param>
/// <param name="Marks">What happens at this step, in words.</param>
public sealed record StepRow(int Number, IImage? Picture, int Milliseconds, bool Mirrored = false, string Marks = "")
{
    /// <summary>How the thumbnail is flipped.</summary>
    public double Flip => Mirrored ? -1 : 1;

    /// <inheritdoc />
    public override string ToString() => FormattableString.Invariant($"Step {Number}, {Milliseconds} ms");
}

/// <summary>A direction of the chosen sheet.</summary>
/// <param name="Index">The row in the order the game uses.</param>
/// <param name="Name">What the maker reads.</param>
public sealed record FacingChoice(int Index, string Name)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}

/// <summary>Making and changing animations: names, pictures, times, directions and hand anchors.</summary>
/// <remarks>
/// A step holds one picture for every direction, so directions never fall out of line.
/// </remarks>
public sealed class AnimationClipEditor : ViewModelBase
{
    private const int TicksPerSecond = TickRate.DefaultHertz;

    private readonly AnimationsViewModel _owner;
    private readonly ObservableCollection<string> _clips = [];
    private readonly ObservableCollection<StepRow> _steps = [];
    private readonly ObservableCollection<FacingChoice> _facings = [];
    private string? _clip;
    internal int FacingIndex { get; private set; }
    private int _step;
    private Bitmap? _sheetBitmap;
    private string? _sheetBitmapPath;
    private bool _reloading;

    internal AnimationClipEditor(AnimationsViewModel owner)
    {
        _owner = owner;
        AddClipCommand = new RelayCommand(AddClip, () => Shown is not null && NewName.Trim().Length > 0);
        RenameClipCommand = new RelayCommand(RenameClip, () =>
            SelectedClip is not (null or "idle") && NewName.Trim().Length > 0
        );
        DeleteClipCommand = new RelayCommand(DeleteClip, () => SelectedClip is not (null or "idle"));
        MirrorCommand = new RelayCommand(Mirror, () => OtherSide() is not null);
        AddStepCommand = new RelayCommand(
            () => ChangeSteps(static (steps, at) => steps.Insert(at + 1, steps[at]), StepIndex + 1, "Step added."),
            () => _steps.Count > 0
        );
        RemoveStepCommand = new RelayCommand(
            () => ChangeSteps(static (steps, at) => steps.RemoveAt(at), Math.Max(0, StepIndex - 1), "Step removed."),
            () => _steps.Count > 1
        );
        EarlierCommand = new RelayCommand(
            () =>
                ChangeSteps(
                    static (steps, at) => (steps[at - 1], steps[at]) = (steps[at], steps[at - 1]),
                    StepIndex - 1,
                    "Step moved."
                ),
            () => StepIndex > 0 && _steps.Count > 1
        );
        LaterCommand = new RelayCommand(
            () =>
                ChangeSteps(
                    static (steps, at) => (steps[at + 1], steps[at]) = (steps[at], steps[at + 1]),
                    StepIndex + 1,
                    "Step moved."
                ),
            () => StepIndex < _steps.Count - 1
        );
        SameTimeCommand = new RelayCommand(
            () =>
            {
                var ticks = TicksOf(StepIndex);
                ChangeClip(clip => Timed(clip, (_, _) => ticks), "Every step takes the same time.");
            },
            () => _steps.Count > 1
        );
        RemovePointCommand = new RelayCommand(
            () => WriteAnchors([StepPicture!.Value], null, $"{SelectedPoint} removed."),
            () => HasOwnAnchor
        );
        CopyPointCommand = new RelayCommand(
            () =>
            {
                var clip = CurrentClip()!;
                WriteAnchors(
                    clip.Directions[Math.Min(FacingIndex, clip.Directions.Count - 1)],
                    StepAnchor,
                    $"{SelectedPoint} set on every step facing this way."
                );
            },
            () => StepPicture is not null
        );
    }

    /// <summary>The animations of the chosen sheet.</summary>
    public IReadOnlyList<string> Clips => _clips;

    /// <summary>The animation being watched.</summary>
    public string? SelectedClip
    {
        get => _clip;
        set
        {
            if (!_owner.Reloading && !_reloading && SetProperty(ref _clip, value))
            {
                _owner.Preview.Tick = 0;
                ShowSteps();
            }
        }
    }

    /// <summary>The steps of the chosen animation.</summary>
    public IReadOnlyList<StepRow> Steps => _steps;

    /// <summary>The directions of the chosen sheet.</summary>
    public IReadOnlyList<FacingChoice> Facings => _facings;

    /// <summary>How many directions a sheet may have.</summary>
    public IReadOnlyList<int> DirectionCounts { get; } = [1, 4, 8];

    /// <summary>Adds an animation named <see cref="NewName"/>.</summary>
    public RelayCommand AddClipCommand { get; }

    /// <summary>Renames the chosen animation to <see cref="NewName"/>.</summary>
    public RelayCommand RenameClipCommand { get; }

    /// <summary>Deletes the chosen animation.</summary>
    public RelayCommand DeleteClipCommand { get; }

    /// <summary>Repeats the chosen step.</summary>
    public RelayCommand AddStepCommand { get; }

    /// <summary>Removes the chosen step.</summary>
    public RelayCommand RemoveStepCommand { get; }

    /// <summary>Moves the chosen step one place earlier.</summary>
    public RelayCommand EarlierCommand { get; }

    /// <summary>Moves the chosen step one place later.</summary>
    public RelayCommand LaterCommand { get; }

    /// <summary>Gives every step the time of the chosen one.</summary>
    public RelayCommand SameTimeCommand { get; }

    /// <summary>Draws the chosen side as the other one flipped, in every animation.</summary>
    public RelayCommand MirrorCommand { get; }

    /// <summary>What <see cref="MirrorCommand"/> does for the chosen direction.</summary>
    public string MirrorText =>
        OtherSide() is { } other && SelectedFacing is { } facing
            ? $"Make {facing.Name.ToLowerInvariant()} a mirror of {_facings[other].Name.ToLowerInvariant()}"
            : "Mirror from the other side";

    /// <summary>The name for a new or renamed animation.</summary>
    public string NewName
    {
        get;
        set
        {
            if (SetProperty(ref field, value ?? string.Empty))
            {
                RaiseEditingStates();
            }
        }
    } = string.Empty;

    /// <summary>The direction whose pictures are listed.</summary>
    public FacingChoice? SelectedFacing
    {
        get => _facings.ElementAtOrDefault(FacingIndex);
        set
        {
            if (!_reloading && !_owner.Reloading && value is not null && value.Index != FacingIndex)
            {
                FacingIndex = value.Index;
                OnPropertyChanged();
                ShowSteps();
            }
        }
    }

    /// <summary>The chosen step, from 0.</summary>
    public int SelectedStep
    {
        get => _step;
        set
        {
            if (!_reloading && !_owner.Reloading && value >= 0 && SetProperty(ref _step, value))
            {
                OnPropertyChanged(nameof(Milliseconds));
                _owner.MarkSet.RaiseMarkStates();
                RaiseEditingStates();
            }
        }
    }

    internal int StepIndex => _step;

    /// <summary>How many directions the chosen sheet has. Changing it changes every animation.</summary>
    public int DirectionCount
    {
        get => Shown?.SpriteSheet is { } sheet ? (int)sheet.Directions : 4;
        set
        {
            if (
                !_owner.Reloading
                && !_reloading
                && value is 1 or 4 or 8
                && Shown?.SpriteSheet is { } sheet
                && value != (int)sheet.Directions
            )
            {
                FacingIndex = 0;
                Write(
                    [
                        .. SheetPatterns
                            .Read(Shown)
                            .Select(clip => clip with { Directions = Turn(clip.Directions, value) }),
                    ],
                    value == 8
                        ? "Eight directions. The diagonals start as copies of left and right."
                        : FormattableString.Invariant($"{value} direction(s).")
                );
            }
        }
    }

    /// <summary>How long the chosen step stays, in thousandths of a second.</summary>
    public int Milliseconds
    {
        get => _steps.ElementAtOrDefault(_step)?.Milliseconds ?? 0;
        set
        {
            var ticks = Math.Max(1, (int)Math.Round(value * TicksPerSecond / 1000d, MidpointRounding.AwayFromZero));
            if (!_reloading && !_owner.Reloading && value > 0 && ticks != TicksOf(_step))
            {
                ChangeClip(clip => Timed(clip, (step, own) => step == _step ? ticks : own), "Time changed.");
            }
        }
    }

    /// <summary>Whether the chosen animation starts over after its last step.</summary>
    public bool Repeats
    {
        get => CurrentClip()?.Loop ?? false;
        set
        {
            if (!_reloading && !_owner.Reloading && CurrentClip() is { } current && current.Loop != value)
            {
                ChangeClip(clip => clip with { Loop = value }, value ? "Repeats." : "Plays once.");
            }
        }
    }

    /// <summary>Whether picking a picture moves every direction the same way.</summary>
    public bool AllDirections
    {
        get;
        set => SetProperty(ref field, value);
    } = true;

    /// <summary>What the game does with the chosen animation.</summary>
    public string ClipHint =>
        SelectedClip switch
        {
            "idle" => "Plays while standing. Every sheet has it.",
            "walk" or "run" => "Steps with the distance covered, so in the game its times are not used.",
            "attack" or "cast" or "hurt" or "death" => "The game plays it by this name.",
            null => string.Empty,
            _ => $"A player starts it by typing /{SelectedClip} in the chat. It ends when they walk.",
        };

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
        CurrentClip() is { } clip && _step >= 0 && _step < clip.Directions[0].Count
            ? clip.Directions[Math.Min(FacingIndex, clip.Directions.Count - 1)][_step]
            : null;

    /// <summary>The hand or head on that picture, as the game would use it.</summary>
    public (int X, int Y)? StepAnchor =>
        StepPicture is { } picture && Shown is { SpriteSheet: not null } asset
            ? SheetAnchors.On(asset, picture, Math.Min(FacingIndex, (int)asset.SpriteSheet.Directions - 1), Point)
            : null;

    /// <summary>Whether that picture has the place set, not guessed from another.</summary>
    public bool HasOwnAnchor => StepPicture is { } picture && Shown?.SpriteSheet?.AnchorOn(picture, Point) is not null;

    /// <summary>What the point shows.</summary>
    public string AnchorHint =>
        HasOwnAnchor
            ? $"The {SelectedPoint.ToLowerInvariant()} is set on this picture."
            : $"Click where the {SelectedPoint.ToLowerInvariant()} is. Until then the point is a guess, or the one of the standing picture.";

    /// <summary>Takes the point off the chosen picture.</summary>
    public RelayCommand RemovePointCommand { get; }

    /// <summary>Puts the point of the chosen picture on every step facing the same way.</summary>
    public RelayCommand CopyPointCommand { get; }

    private AssetDescriptor? Shown => _owner.Preview.Shown;

    private AnchorPoint Point => SelectedPoint == "Head" ? AnchorPoint.Head : AnchorPoint.Hand;

    internal void Show(IReadOnlyList<string> names, string? previous)
    {
        if (!names.SequenceEqual(_clips))
        {
            _reloading = true;
            _clips.Clear();
            foreach (var name in names)
            {
                _clips.Add(name);
            }

            _reloading = false;
        }

        // A refilled box has dropped its choice. Saying "none" first makes it take the same name again.
        _clip = null;
        OnPropertyChanged(nameof(SelectedClip));
        _clip =
            previous is not null && names.Contains(previous) ? previous
            : names.Contains("walk") ? "walk"
            : names.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedClip));
    }

    internal void Clear()
    {
        _clip = null;
        _reloading = true;
        _clips.Clear();
        _steps.Clear();
        _facings.Clear();
        _reloading = false;
        OnPropertyChanged(nameof(SelectedClip));
        OnPropertyChanged(nameof(Steps));
        OnPropertyChanged(nameof(SelectedFacing));
    }

    internal void RaiseEditingStates()
    {
        AddClipCommand.RaiseCanExecuteChanged();
        RenameClipCommand.RaiseCanExecuteChanged();
        DeleteClipCommand.RaiseCanExecuteChanged();
        MirrorCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(MirrorText));
        AddStepCommand.RaiseCanExecuteChanged();
        RemoveStepCommand.RaiseCanExecuteChanged();
        EarlierCommand.RaiseCanExecuteChanged();
        LaterCommand.RaiseCanExecuteChanged();
        SameTimeCommand.RaiseCanExecuteChanged();
    }

    internal void PickPicture(int x, int y)
    {
        if (Shown is not { Frames: [var cell, ..] } asset || CurrentClip() is not { } current || x < 0 || y < 0)
        {
            return;
        }

        var grid = SheetPatterns.Grid(asset.Frames);
        var (column, row) = ((x - grid.Left) / grid.Across, (y - grid.Top) / grid.Down);
        var (left, top) = (grid.Left + (column * grid.Across), grid.Top + (row * grid.Down));
        // A click in a gap picks nothing.
        if (
            x < left
            || y < top
            || x >= left + cell.Width
            || y >= top + cell.Height
            || left + cell.Width > asset.Width
            || top + cell.Height > asset.Height
            || FacingIndex >= current.Directions.Count
            || _step >= current.Directions[FacingIndex].Count
        )
        {
            return;
        }

        var chosen = current.Directions[FacingIndex][_step];
        var (across, down) = (left - chosen.X, top - chosen.Y);
        AnimationFrame Moved(AnimationFrame frame, int direction)
        {
            if (direction != FacingIndex && !AllDirections)
            {
                return frame;
            }

            var moved = frame with { X = frame.X + across, Y = frame.Y + down };
            // A direction with no picture there keeps its own.
            return
                moved.X >= 0
                && moved.Y >= 0
                && moved.X + moved.Width <= asset.Width
                && moved.Y + moved.Height <= asset.Height
                ? moved
                : frame;
        }

        ChangeClip(
            clip =>
                clip with
                {
                    Directions =
                    [
                        .. clip.Directions.Select(
                            (pictures, direction) =>
                                (IReadOnlyList<AnimationFrame>)
                                    [
                                        .. pictures.Select(
                                            (frame, step) => step == _step ? Moved(frame, direction) : frame
                                        ),
                                    ]
                        ),
                    ],
                },
            FormattableString.Invariant($"Picture of step {_step + 1} changed.")
        );
    }

    internal void PlacePoint(int x, int y)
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

    internal void ShowDirections()
    {
        var count = Shown?.SpriteSheet is { } sheet ? (int)sheet.Directions : 0;
        if (count != _facings.Count)
        {
            string[] names = count switch
            {
                1 => ["Every direction"],
                4 => ["Up", "Right", "Down", "Left"],
                8 => ["Up", "Up right", "Right", "Down right", "Down", "Down left", "Left", "Up left"],
                _ => [],
            };
            var was = _reloading;
            var wasOwner = _owner.Reloading;
            _reloading = true;
            _owner.Reloading = true;
            _facings.Clear();
            for (var index = 0; index < names.Length; index++)
            {
                _facings.Add(new FacingChoice(index, names[index]));
            }

            _reloading = was;
            _owner.Reloading = wasOwner;
            // Down is the direction a maker looks at first.
            FacingIndex =
                count == 4 ? 2
                : count == 8 ? 4
                : 0;
        }

        OnPropertyChanged(nameof(SelectedFacing));
        OnPropertyChanged(nameof(DirectionCount));
    }

    internal void ShowSteps()
    {
        _reloading = true;
        _steps.Clear();
        if (CurrentClip() is { } clip && FacingIndex < clip.Directions.Count)
        {
            var bitmap = SheetBitmap();
            foreach (var (frame, step) in clip.Directions[FacingIndex].Select(static (frame, step) => (frame, step)))
            {
                var picture = bitmap is null
                    ? null
                    : new CroppedBitmap(bitmap, new PixelRect(frame.X, frame.Y, frame.Width, frame.Height));
                var ticks = clip.FrameTicks ?? frame.DurationTicks;
                _steps.Add(
                    new StepRow(
                        step + 1,
                        picture,
                        (int)Math.Round(ticks * 1000d / TicksPerSecond),
                        frame.Mirrored,
                        AnimationMarkEditor.MarkText(clip, step)
                    )
                );
            }
        }

        _owner.MarkSet.ShowNextChoices();
        _reloading = false;
        _step = Math.Clamp(_step, 0, Math.Max(0, _steps.Count - 1));
        OnPropertyChanged(nameof(SelectedStep));
        OnPropertyChanged(nameof(Milliseconds));
        OnPropertyChanged(nameof(Repeats));
        OnPropertyChanged(nameof(ClipHint));
        _owner.MarkSet.RaiseMarkStates();
        RaiseEditingStates();
    }

    internal SheetClip? CurrentClip() =>
        Shown?.SpriteSheet is null || SelectedClip is null
            ? null
            : SheetPatterns.Read(Shown).FirstOrDefault(clip => clip.Name == SelectedClip);

    internal void ChangeClip(Func<SheetClip, SheetClip> change, string said)
    {
        if (Shown?.SpriteSheet is null || SelectedClip is not { } name)
        {
            return;
        }

        Write([.. SheetPatterns.Read(Shown).Select(clip => clip.Name == name ? change(clip) : clip)], said);
    }

    private void Write(IReadOnlyList<SheetClip> clips, string said)
    {
        if (
            _owner.Session is null
            || _owner.SelectedSheet is not { } entry
            || !_owner.Assets.TryGet(entry.Id, out var asset)
        )
        {
            return;
        }

        var cut = SheetPatterns.Build(clips, asset.SpriteSheet?.Anchors ?? default);
        _owner.ApplyEdit(new SetSheetAnimationsEdit(asset.Id, cut.Frames, cut.Sheet, asset.PivotX, asset.PivotY), said);
    }

    private int TicksOf(int step) =>
        CurrentClip() is { } clip && step < clip.Directions[0].Count
            ? clip.FrameTicks ?? clip.Directions[Math.Min(FacingIndex, clip.Directions.Count - 1)][step].DurationTicks
            : 0;

    // Times live on the pictures, so one shared time is first copied onto each of them.
    private static SheetClip Timed(SheetClip clip, Func<int, int, int> ticks) =>
        clip with
        {
            FrameTicks = null,
            Directions =
            [
                .. clip.Directions.Select(pictures =>
                    (IReadOnlyList<AnimationFrame>)
                        [
                            .. pictures.Select(
                                (frame, step) =>
                                    frame with
                                    {
                                        DurationTicks = ticks(step, clip.FrameTicks ?? frame.DurationTicks),
                                    }
                            ),
                        ]
                ),
            ],
        };

    // The change is made to the step numbers, so every direction and the marks move alike.
    private void ChangeSteps(Action<List<int>, int> change, int select, string said)
    {
        var at = _step;
        _step = select;
        ChangeClip(
            clip =>
            {
                var order = Enumerable.Range(0, clip.Directions[0].Count).ToList();
                change(order, at);
                return clip with
                {
                    Directions =
                    [
                        .. clip.Directions.Select(pictures =>
                            (IReadOnlyList<AnimationFrame>)[.. order.Select(from => pictures[from])]
                        ),
                    ],
                    // A repeated step starts without marks; a removed one takes its marks with it.
                    Marks =
                    [
                        .. order
                            .Select((from, to) => (From: from, To: to))
                            .DistinctBy(static step => step.From)
                            .SelectMany(step =>
                                (clip.Marks.IsDefault ? [] : clip.Marks)
                                    .Where(mark => mark.Step == step.From)
                                    .Select(mark => mark with { Step = step.To })
                            ),
                    ],
                };
            },
            said
        );
    }

    private string? Name()
    {
        var name = NewName.Trim().ToLowerInvariant();
        if (!_clips.Contains(name))
        {
            return name;
        }

        _owner.SetStatus($"There is already an animation called {name}.");
        return null;
    }

    private void AddClip()
    {
        if (Shown?.SpriteSheet is null || Name() is not { } name)
        {
            return;
        }

        var clips = SheetPatterns.Read(Shown).ToList();
        var idle = clips.First(static clip => clip.Name == "idle");
        clips.Add(
            idle with
            {
                Name = name,
                Loop = name is not ("attack" or "cast" or "hurt" or "death"),
                Next = null,
                Marks = default,
            }
        );
        _clip = name;
        _step = 0;
        NewName = string.Empty;
        Write(clips, $"Added {name}. Press Add step, then click its pictures on the sheet.");
    }

    private void RenameClip()
    {
        if (Shown?.SpriteSheet is null || SelectedClip is not { } old || old == "idle" || Name() is not { } name)
        {
            return;
        }

        List<SheetClip> clips =
        [
            .. SheetPatterns
                .Read(Shown)
                .Select(clip => clip.Next == old ? clip with { Next = name } : clip)
                .Select(clip => clip.Name == old ? clip with { Name = name } : clip),
        ];
        _clip = name;
        NewName = string.Empty;
        Write(clips, $"Renamed {old} to {name}.");
    }

    private void DeleteClip()
    {
        if (Shown?.SpriteSheet is null || SelectedClip is not { } name || name == "idle")
        {
            return;
        }

        Write([.. SheetPatterns.Read(Shown).Where(clip => clip.Name != name)], $"Deleted {name}. Undo brings it back.");
    }

    // Left and right are each other's mirror; so are the diagonals of one height.
    private int? OtherSide() =>
        (_facings.Count, FacingIndex) switch
        {
            (4, 1 or 3) => 4 - FacingIndex,
            (8, 1 or 2 or 3 or 5 or 6 or 7) => 8 - FacingIndex,
            _ => null,
        };

    private void Mirror()
    {
        if (Shown?.SpriteSheet is null || OtherSide() is not { } other)
        {
            return;
        }

        var target = FacingIndex;
        Write(
            [
                .. SheetPatterns
                    .Read(Shown)
                    .Select(clip =>
                        clip with
                        {
                            Directions =
                            [
                                .. clip.Directions.Select(
                                    (pictures, direction) =>
                                        direction == target
                                            ?
                                            [
                                                .. clip.Directions[other]
                                                    .Select(static frame => frame with { Mirrored = !frame.Mirrored }),
                                            ]
                                            : pictures
                                ),
                            ],
                        }
                    ),
            ],
            $"{_facings[target].Name} is now {_facings[other].Name.ToLowerInvariant()} mirrored, in every animation."
        );
    }

    // Rows are up, right, down, left, or clockwise from up when there are eight.
    private static IReadOnlyList<IReadOnlyList<AnimationFrame>> Turn(
        IReadOnlyList<IReadOnlyList<AnimationFrame>> from,
        int count
    )
    {
        var four = from.Count switch
        {
            1 => [from[0], from[0], from[0], from[0]],
            8 => [from[0], from[2], from[4], from[6]],
            _ => from,
        };
        return count switch
        {
            1 => [four[2]],
            4 => four,
            _ => [four[0], four[1], four[1], four[1], four[2], four[3], four[3], four[3]],
        };
    }

    private Bitmap? SheetBitmap()
    {
        var path = _owner.Preview.ImagePath;
        if (!string.Equals(path, _sheetBitmapPath, StringComparison.Ordinal))
        {
            _sheetBitmap?.Dispose();
            _sheetBitmapPath = path;
            _sheetBitmap = path is not null && File.Exists(path) ? new Bitmap(path) : null;
        }

        return _sheetBitmap;
    }

    private void WriteAnchors(IReadOnlyList<AnimationFrame> pictures, (int X, int Y)? at, string said)
    {
        if (
            _owner.Session is null
            || _owner.SelectedSheet is not { } entry
            || !_owner.Assets.TryGet(entry.Id, out var asset)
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
        _owner.ApplyEdit(
            new SetSheetAnimationsEdit(
                asset.Id,
                Shown.Frames,
                new SpriteSheetDefinition(sheet.Directions, sheet.Animations, [.. anchors]),
                Shown.PivotX,
                Shown.PivotY
            ),
            said
        );
    }

    internal void RaiseAnchorStatesPublic() => RaiseAnchorStates();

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
