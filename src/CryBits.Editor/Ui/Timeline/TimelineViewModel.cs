namespace CryBits.Editor.Ui.Timeline;

/// <summary>The tracks of a time line and the moment being looked at.</summary>
public sealed class TimelineViewModel : ViewModelBase
{
    private const int Marks = 5;

    private readonly Action<double> _seek;

    /// <summary>Creates a time line.</summary>
    /// <param name="seek">What looking at a moment does.</param>
    public TimelineViewModel(Action<double> seek)
    {
        _seek = seek;
    }

    /// <summary>The rows.</summary>
    public IReadOnlyList<TimelineTrack> Tracks { get; private set; } = [];

    /// <summary>The times written on the ruler.</summary>
    public IReadOnlyList<TimelineMark> Ruler { get; private set; } = [];

    /// <summary>The length shown, in time line units.</summary>
    public double Span { get; private set; } = 1;

    /// <summary>The room one ruler mark has, in time line units.</summary>
    public double MarkLength => Span / Marks;

    /// <summary>The moment being looked at.</summary>
    public double Position
    {
        get;
        set => SetProperty(ref field, value);
    }

    /// <summary>Whether the moment can be shown on these tracks.</summary>
    public bool ShowsPosition
    {
        get;
        set => SetProperty(ref field, value);
    } = true;

    /// <summary>Replaces the rows.</summary>
    /// <param name="tracks">The rows.</param>
    /// <param name="span">The length shown.</param>
    /// <param name="format">Words for a time.</param>
    public void Show(IReadOnlyList<TimelineTrack> tracks, double span, Func<double, string> format)
    {
        Tracks = tracks;
        Span = Math.Max(1, span);
        Ruler =
        [
            .. Enumerable.Range(0, Marks).Select(i => new TimelineMark(Span * i / Marks, format(Span * i / Marks))),
        ];
        OnPropertyChanged(nameof(Tracks));
        OnPropertyChanged(nameof(Span));
        OnPropertyChanged(nameof(MarkLength));
        OnPropertyChanged(nameof(Ruler));
    }

    /// <summary>The step dragged times round to.</summary>
    public double Step { get; set; } = 1;

    /// <summary>Where a moved clip lands: on a nearby edge of another, on the playhead, or on a whole step.</summary>
    /// <param name="clip">The clip being moved.</param>
    /// <param name="delta">How far it was dragged.</param>
    /// <param name="near">How close an edge pulls; 0 turns snapping off.</param>
    public double MoveTo(TimelineClip clip, double delta, double near)
    {
        if (!clip.CanMove)
        {
            return clip.Start;
        }

        var wanted = clip.Start + delta;
        var start = near > 0 ? Snap(clip, wanted, clip.Length, near) : Math.Round(wanted);
        return Math.Clamp(start, clip.Edit!.MinStart, clip.Edit.MaxStart);
    }

    /// <summary>How long a clip becomes when its end is dragged.</summary>
    /// <param name="clip">The clip being resized.</param>
    /// <param name="delta">How far its end was dragged.</param>
    /// <param name="near">How close an edge pulls; 0 turns snapping off.</param>
    public double ResizeTo(TimelineClip clip, double delta, double near)
    {
        if (!clip.CanResize)
        {
            return clip.Length;
        }

        var wanted = clip.Start + clip.Length + delta;
        var end = near > 0 ? Snap(clip, wanted, 0, near) : Math.Round(wanted);
        return Math.Clamp(end - clip.Start, clip.Edit!.MinLength, clip.Edit.MaxLength);
    }

    // The clip's start or end sticks to the nearest mark; with none near, its start takes a whole step.
    private double Snap(TimelineClip clip, double start, double length, double near)
    {
        var marks = Tracks
            .SelectMany(static track => track.Clips)
            .Where(other => other.Name != clip.Name)
            .SelectMany(static other => new[] { other.Start, other.Start + other.Length })
            .Append(0);
        if (ShowsPosition)
        {
            marks = marks.Append(Math.Round(Position));
        }

        var best = double.NaN;
        var distance = near;
        foreach (var mark in marks)
        {
            foreach (var edge in length > 0 ? new[] { 0, length } : [0])
            {
                var gap = Math.Abs(start + edge - mark);
                if (gap <= distance)
                {
                    (best, distance) = (mark - edge, gap);
                }
            }
        }

        return double.IsNaN(best) ? Math.Round(start / Step) * Step : best;
    }

    /// <summary>Looks at the moment this far along the ruler.</summary>
    /// <param name="share">From 0 to 1.</param>
    public void SeekShare(double share) => _seek(Math.Clamp(share, 0, 1) * Span);
}
