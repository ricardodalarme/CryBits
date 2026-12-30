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

    /// <summary>Looks at the moment this far along the ruler.</summary>
    /// <param name="share">From 0 to 1.</param>
    public void SeekShare(double share) => _seek(Math.Clamp(share, 0, 1) * Span);
}
