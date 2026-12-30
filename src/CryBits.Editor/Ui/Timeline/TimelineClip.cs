namespace CryBits.Editor.Ui.Timeline;

/// <summary>The colour family of a clip, so tracks can be told apart.</summary>
public enum TimelineTone
{
    /// <summary>Plain.</summary>
    Neutral,

    /// <summary>The accent colour.</summary>
    Accent,

    /// <summary>The success colour.</summary>
    Success,

    /// <summary>The warning colour.</summary>
    Warning,

    /// <summary>The error colour.</summary>
    Error,
}

/// <summary>What of a clip can be changed on the time line, and between which limits.</summary>
/// <param name="MinStart">The earliest start.</param>
/// <param name="MaxStart">The latest start; no later than <paramref name="MinStart"/> when it cannot move.</param>
/// <param name="MinLength">The shortest length.</param>
/// <param name="MaxLength">The longest; no longer than <paramref name="MinLength"/> when it cannot be resized.</param>
/// <param name="Commit">Writes a new start and length as one change.</param>
public sealed record TimelineEdit(
    double MinStart,
    double MaxStart,
    double MinLength,
    double MaxLength,
    Action<double, double> Commit
);

/// <summary>One thing that happens on a time line.</summary>
/// <param name="Name">What it is, unique on its time line.</param>
/// <param name="Label">The words on its bar.</param>
/// <param name="Start">When it starts, in the time line's units.</param>
/// <param name="Length">How long it takes; 0 for an instant.</param>
/// <param name="Times">Its start and end in words.</param>
/// <param name="Tone">Its colour family.</param>
/// <param name="IsSelected">Whether it is the chosen one.</param>
/// <param name="Select">What clicking it does.</param>
public sealed record TimelineClip(
    string Name,
    string Label,
    double Start,
    double Length,
    string Times,
    TimelineTone Tone,
    bool IsSelected,
    RelayCommand Select
)
{
    /// <summary>The row inside its track; clips that would cover each other take different rows.</summary>
    public int Lane { get; init; }

    /// <summary>What can be changed by dragging, or <see langword="null"/> for nothing.</summary>
    public TimelineEdit? Edit { get; init; }

    /// <summary>Whether it can start at another time.</summary>
    public bool CanMove => Edit is { } edit && edit.MaxStart > edit.MinStart;

    /// <summary>Whether it can last another time.</summary>
    public bool CanResize => Edit is { } edit && edit.MaxLength > edit.MinLength;

    /// <summary>The name, times and how to change them, shown when the pointer rests on the bar.</summary>
    public string Tip =>
        $"{Name}: {Label}\n{Times}"
        + (CanMove ? "\nDrag or press Left and Right to move." : string.Empty)
        + (CanResize ? "\nDrag the right edge or press Shift with Left and Right to resize." : string.Empty);

    /// <summary>Whether it has the plain colour.</summary>
    public bool IsNeutral => Tone == TimelineTone.Neutral;

    /// <summary>Whether it has the accent colour.</summary>
    public bool IsAccent => Tone == TimelineTone.Accent;

    /// <summary>Whether it has the success colour.</summary>
    public bool IsSuccess => Tone == TimelineTone.Success;

    /// <summary>Whether it has the warning colour.</summary>
    public bool IsWarning => Tone == TimelineTone.Warning;

    /// <summary>Whether it has the error colour.</summary>
    public bool IsError => Tone == TimelineTone.Error;
}

/// <summary>A named row of a time line.</summary>
/// <param name="Name">What kind of thing is on it.</param>
/// <param name="Clips">What happens on it, each with its row assigned.</param>
public sealed record TimelineTrack(string Name, IReadOnlyList<TimelineClip> Clips)
{
    /// <summary>A track whose clips are spread over rows so that none hides another.</summary>
    /// <param name="name">What kind of thing is on it.</param>
    /// <param name="clips">The clips.</param>
    /// <param name="shortest">The room, in time line units, even an instant takes.</param>
    public static TimelineTrack Packed(string name, IEnumerable<TimelineClip> clips, double shortest)
    {
        var ends = new List<double>();
        var placed = new List<TimelineClip>();
        foreach (var clip in clips.OrderBy(static clip => clip.Start))
        {
            var lane = ends.FindIndex(end => end <= clip.Start);
            if (lane < 0)
            {
                lane = ends.Count;
                ends.Add(0);
            }

            ends[lane] = clip.Start + Math.Max(clip.Length, shortest);
            placed.Add(clip with { Lane = lane });
        }

        return new TimelineTrack(name, placed);
    }
}

/// <summary>A time written on the ruler.</summary>
/// <param name="Start">Where it is, in time line units.</param>
/// <param name="Text">What it says.</param>
public sealed record TimelineMark(double Start, string Text);
