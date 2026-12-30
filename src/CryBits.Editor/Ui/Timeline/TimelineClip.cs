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

    /// <summary>The name and times, shown when the pointer rests on the bar.</summary>
    public string Tip => $"{Name}: {Label}\n{Times}";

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
