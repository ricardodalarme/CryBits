using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Media.Imaging;
using CryBits.Content.Assets;
using CryBits.Content.Pipeline.Folders;
using CryBits.Core.Time;

namespace CryBits.Editor.Panels.Animations;

/// <summary>The steps of the chosen animation: their pictures, times and directions.</summary>
/// <remarks>A step holds one picture for every direction, so directions never fall out of line.</remarks>
public sealed class AnimationTimeline : ViewModelBase
{
    private const int TicksPerSecond = TickRate.DefaultHertz;

    private readonly AnimationsViewModel _owner;
    private readonly ObservableCollection<StepRow> _steps = [];
    private readonly ObservableCollection<FacingChoice> _facings = [];
    private int _step;
    private bool _reloading;

    internal AnimationTimeline(AnimationsViewModel owner)
    {
        _owner = owner;
        AddStepCommand = new RelayCommand(
            () => ChangeSteps(static (steps, at) => steps.Insert(at + 1, steps[at]), _step + 1, "Step added."),
            () => _steps.Count > 0
        );
        RemoveStepCommand = new RelayCommand(
            () => ChangeSteps(static (steps, at) => steps.RemoveAt(at), Math.Max(0, _step - 1), "Step removed."),
            () => _steps.Count > 1
        );
        EarlierCommand = new RelayCommand(
            () =>
                ChangeSteps(
                    static (steps, at) => (steps[at - 1], steps[at]) = (steps[at], steps[at - 1]),
                    _step - 1,
                    "Step moved."
                ),
            () => _step > 0 && _steps.Count > 1
        );
        LaterCommand = new RelayCommand(
            () =>
                ChangeSteps(
                    static (steps, at) => (steps[at + 1], steps[at]) = (steps[at], steps[at + 1]),
                    _step + 1,
                    "Step moved."
                ),
            () => _step < _steps.Count - 1
        );
        SameTimeCommand = new RelayCommand(
            () =>
            {
                var ticks = TicksOf(_step);
                _owner.ClipList.Change(
                    clip => AnimationClipMath.Timed(clip, (_, _) => ticks),
                    "Every step takes the same time."
                );
            },
            () => _steps.Count > 1
        );
        MirrorCommand = new RelayCommand(Mirror, () => OtherSide() is not null);
    }

    internal int FacingIndex { get; private set; }

    internal int StepIndex => _step;

    /// <summary>The steps of the chosen animation.</summary>
    public IReadOnlyList<StepRow> Steps => _steps;

    /// <summary>The directions of the chosen sheet.</summary>
    public IReadOnlyList<FacingChoice> Facings => _facings;

    /// <summary>How many directions a sheet may have.</summary>
    public IReadOnlyList<int> DirectionCounts { get; } = [1, 4, 8];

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

    /// <summary>The title of the step list, naming the direction it shows.</summary>
    public string Title => SelectedFacing is { } facing ? $"Steps · {facing.Name}" : "Steps";

    /// <summary>The title of the chosen step.</summary>
    public string StepTitle => FormattableString.Invariant($"Step {_step + 1}");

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
                Show();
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
                RaiseStepStates();
            }
        }
    }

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
                _owner.ClipList.Write(
                    [
                        .. SheetPatterns
                            .Read(Shown)
                            .Select(clip => clip with { Directions = AnimationClipMath.Turn(clip.Directions, value) }),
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
                _owner.ClipList.Change(
                    clip => AnimationClipMath.Timed(clip, (step, own) => step == _step ? ticks : own),
                    "Time changed."
                );
            }
        }
    }

    /// <summary>Whether the picture of the chosen step is flipped, in the chosen direction.</summary>
    public bool Flipped
    {
        get => Picture?.Mirrored ?? false;
        set
        {
            if (!_reloading && !_owner.Reloading && Picture is { } picture && picture.Mirrored != value)
            {
                _owner.ClipList.Change(
                    clip =>
                        AnimationClipMath.WithStep(clip, _step, (frame, direction) =>
                            direction == FacingIndex ? frame with { Mirrored = value } : frame
                        ),
                    value ? "Picture flipped." : "Picture no longer flipped."
                );
            }
        }
    }

    /// <summary>Whether picking a picture moves every direction the same way.</summary>
    public bool AllDirections
    {
        get;
        set => SetProperty(ref field, value);
    } = true;

    internal AnimationFrame? Picture =>
        _owner.ClipList.CurrentClip() is { } clip && _step >= 0 && _step < clip.Directions[0].Count
            ? clip.Directions[Math.Min(FacingIndex, clip.Directions.Count - 1)][_step]
            : null;

    private AssetDescriptor? Shown => _owner.Preview.Shown;

    /// <summary>Puts the picture at a place on the sheet into the chosen step.</summary>
    /// <param name="x">Pixels from the left of the image.</param>
    /// <param name="y">Pixels from the top of the image.</param>
    public void PickPicture(int x, int y)
    {
        if (
            Shown is { } asset
            && _owner.ClipList.CurrentClip() is { } current
            && AnimationClipMath.WithPictureAt(current, asset, (FacingIndex, _step), (x, y), AllDirections) is { } moved
        )
        {
            _owner.ClipList.Change(_ => moved, FormattableString.Invariant($"Picture of step {_step + 1} changed."));
        }
    }

    internal void Restart() => _step = 0;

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
            var was = _owner.Reloading;
            _reloading = true;
            _owner.Reloading = true;
            _facings.Clear();
            for (var index = 0; index < names.Length; index++)
            {
                _facings.Add(new FacingChoice(index, names[index]));
            }

            _reloading = false;
            _owner.Reloading = was;
            // Down is the direction a maker looks at first.
            FacingIndex =
                count == 4 ? 2
                : count == 8 ? 4
                : 0;
        }

        OnPropertyChanged(nameof(SelectedFacing));
        OnPropertyChanged(nameof(DirectionCount));
    }

    internal void Show()
    {
        _reloading = true;
        _steps.Clear();
        if (_owner.ClipList.CurrentClip() is { } clip && FacingIndex < clip.Directions.Count)
        {
            var bitmap = _owner.Pictures.Get(_owner.Preview.ImagePath);
            foreach (var (frame, step) in clip.Directions[FacingIndex].Select(static (frame, step) => (frame, step)))
            {
                var ticks = clip.FrameTicks ?? frame.DurationTicks;
                _steps.Add(
                    new StepRow(
                        step + 1,
                        Crop(bitmap, frame),
                        (int)Math.Round(ticks * 1000d / TicksPerSecond),
                        frame.Mirrored,
                        AnimationMarkEditor.MarkText(clip, step)
                    )
                );
            }
        }

        _owner.Marks.ShowNextChoices();
        _reloading = false;
        _step = Math.Clamp(_step, 0, Math.Max(0, _steps.Count - 1));
        _owner.ClipList.RaiseStates();
        RaiseStepStates();
    }

    internal void Clear()
    {
        _reloading = true;
        _steps.Clear();
        _facings.Clear();
        _reloading = false;
        OnPropertyChanged(nameof(SelectedFacing));
        RaiseStepStates();
    }

    private static CroppedBitmap? Crop(Bitmap? bitmap, AnimationFrame frame) =>
        bitmap is null ? null : new CroppedBitmap(bitmap, new PixelRect(frame.X, frame.Y, frame.Width, frame.Height));

    private void RaiseStepStates()
    {
        OnPropertyChanged(nameof(SelectedStep));
        OnPropertyChanged(nameof(Milliseconds));
        OnPropertyChanged(nameof(Flipped));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(StepTitle));
        OnPropertyChanged(nameof(MirrorText));
        AddStepCommand.RaiseCanExecuteChanged();
        RemoveStepCommand.RaiseCanExecuteChanged();
        EarlierCommand.RaiseCanExecuteChanged();
        LaterCommand.RaiseCanExecuteChanged();
        SameTimeCommand.RaiseCanExecuteChanged();
        MirrorCommand.RaiseCanExecuteChanged();
        _owner.Marks.RaiseMarkStates();
        _owner.Preview.FeedMap();
        _owner.RaiseHeading();
    }

    private int TicksOf(int step) =>
        _owner.ClipList.CurrentClip() is { } clip && step < clip.Directions[0].Count
            ? clip.FrameTicks ?? clip.Directions[Math.Min(FacingIndex, clip.Directions.Count - 1)][step].DurationTicks
            : 0;

    private void ChangeSteps(Action<List<int>, int> change, int select, string said)
    {
        var at = _step;
        _step = select;
        _owner.ClipList.Change(clip => AnimationClipMath.Reordered(clip, at, change), said);
    }

    private int? OtherSide() => AnimationClipMath.OtherSide(_facings.Count, FacingIndex);

    private void Mirror()
    {
        if (Shown?.SpriteSheet is null || OtherSide() is not { } other)
        {
            return;
        }

        var target = FacingIndex;
        _owner.ClipList.Write(
            [.. SheetPatterns.Read(Shown).Select(clip => AnimationClipMath.Mirrored(clip, target, other))],
            $"{_facings[target].Name} is now {_facings[other].Name.ToLowerInvariant()} mirrored, in every animation."
        );
    }
}
