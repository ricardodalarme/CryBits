using CryBits.Content.Assets;
using CryBits.Editor.Rendering;

namespace CryBits.Editor.Panels.Animations;

/// <summary>Watching the chosen animation on the casting preview ground.</summary>
public sealed class AnimationPreview : ViewModelBase
{
    private readonly AnimationsViewModel _owner;
    private int _beat;

    internal AnimationPreview(AnimationsViewModel owner)
    {
        _owner = owner;
        PlayPauseCommand = new RelayCommand(() => IsPlaying = !IsPlaying);
        StepCommand = new RelayCommand(Step);
    }

    /// <summary>The sheet as the game plays it, or <see langword="null"/> when it is not cut.</summary>
    public AssetDescriptor? Shown
    {
        get;
        private set => SetProperty(ref field, value);
    }

    /// <summary>The image file of the chosen sheet.</summary>
    public string? ImagePath => _owner.Cutter.SelectedSheet is { } sheet ? _owner.Images.FileOf(sheet.Id) : null;

    /// <summary>What the chosen sheet holds, in words.</summary>
    public string Summary
    {
        get;
        private set => SetProperty(ref field, value);
    } = string.Empty;

    /// <summary>Whether the preview runs.</summary>
    public bool IsPlaying
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(PlayText));
            }
        }
    } = true;

    /// <summary>The label of the play button.</summary>
    public string PlayText => IsPlaying ? "Pause" : "Play";

    /// <summary>The speeds the preview offers.</summary>
    public IReadOnlyList<string> Speeds { get; } = ["1×", "½×", "¼×"];

    /// <summary>How fast the preview runs.</summary>
    public string Speed
    {
        get;
        set
        {
            if (value is not null)
            {
                SetProperty(ref field, value);
            }
        }
    } = "1×";

    /// <summary>Whether the preview also shows the step before, lightly.</summary>
    public bool ShowPrevious
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>The casting preview's ground tile size, at its two-times zoom.</summary>
    public int GroundTileSize => _owner.TileSize * 2;

    /// <summary>The preview clock, in game ticks.</summary>
    public long Tick
    {
        get;
        internal set
        {
            if (SetProperty(ref field, value))
            {
                Refresh();
            }
        }
    }

    /// <summary>Starts or stops the preview.</summary>
    public RelayCommand PlayPauseCommand { get; }

    /// <summary>Shows the next picture while paused.</summary>
    public RelayCommand StepCommand { get; }

    /// <summary>The animation playing.</summary>
    public string? Animation => _owner.ClipList.SelectedClip;

    /// <summary>The sheet drawn and what it wears.</summary>
    public IReadOnlyList<PreviewLayer> Layers => _owner.Wardrobe.Layers;

    /// <summary>The direction shown, from 0.</summary>
    public int Direction => _owner.Timeline.FacingIndex;

    /// <summary>Moves the preview by one beat of the game clock, if it is playing.</summary>
    public void Advance()
    {
        var every = Speed switch
        {
            "½×" => 2,
            "¼×" => 4,
            _ => 1,
        };
        if (IsPlaying && ++_beat % every == 0)
        {
            Tick++;
        }
    }

    internal void Show()
    {
        var asset = _owner.Cutter.SelectedSheet is { } entry ? _owner.Wardrobe.AsPlayed(entry.Id) : null;
        var note = string.Empty;
        if (
            _owner.Cutter.SelectedSheet is { } chosen
            && _owner.Assets.TryGet(chosen.Id, out var raw)
            && raw.SpriteSheet is null
        )
        {
            note = asset is null
                ? "Not cut yet. Pick a pattern and press Cut."
                : "Not cut yet: the game reads it as a 3 × 4 walking sheet.";
        }

        var names = asset?.SpriteSheet?.Animations.Select(static clip => clip.Name).ToArray() ?? [];
        Shown = asset;
        _owner.ClipList.Show(names);
        OnPropertyChanged(nameof(ImagePath));
        OnPropertyChanged(nameof(GroundTileSize));
        Summary = asset?.SpriteSheet is { } sheet ? Describe(asset, sheet, note) : note;
        _owner.Timeline.ShowDirections();
        _owner.Timeline.Show();
        _owner.Wardrobe.Dress();
    }

    internal void Clear()
    {
        Shown = null;
        Summary = string.Empty;
    }

    internal void Refresh()
    {
        OnPropertyChanged(nameof(Animation));
        OnPropertyChanged(nameof(Layers));
        OnPropertyChanged(nameof(Direction));
    }

    private static string Describe(AssetDescriptor asset, SpriteSheetDefinition sheet, string note)
    {
        var frame = asset.Frames[0];
        var clips = string.Join(
            ", ",
            sheet.Animations.Select(clip =>
                FormattableString.Invariant($"{clip.Name} ({clip.FramesPerDirection(sheet.Directions)})")
            )
        );
        var facing =
            sheet.Directions == SpriteSheetDirections.One ? "1 direction" : $"{(int)sheet.Directions} directions";
        var text = FormattableString.Invariant($"{frame.Width}×{frame.Height} pixels · {facing} · {clips}");
        return note.Length == 0 ? text : $"{note} {text}";
    }

    private void Step()
    {
        IsPlaying = false;
        if (
            Shown is not { SpriteSheet: { } sheet } asset
            || _owner.ClipList.SelectedClip is null
            || !sheet.TryGetAnimation(_owner.ClipList.SelectedClip, out var clip)
        )
        {
            return;
        }

        // Jump to the start of the next picture of the first direction.
        var elapsed = 0L;
        var count = clip!.FramesPerDirection(sheet.Directions);
        var lengths = Enumerable
            .Range(0, count)
            .Select(picture => (long)(clip.FrameTicks ?? asset.Frames[clip.FrameIndices[picture]].DurationTicks))
            .ToArray();
        var position = SheetPreviewControl.Elapsed(asset, clip, Tick);
        if (position >= lengths.Sum())
        {
            Tick += 1;
            return;
        }

        foreach (var length in lengths)
        {
            elapsed += length;
            if (elapsed > position)
            {
                break;
            }
        }

        Tick += elapsed - position;
    }
}
